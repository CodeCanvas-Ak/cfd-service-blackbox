[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location -LiteralPath $repoRoot

function Fail([string] $message) {
    throw "Repository hygiene failed: $message"
}

function Read-RequiredFile([string] $relativePath) {
    $path = Join-Path $repoRoot $relativePath
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        Fail "required file is missing: $relativePath"
    }
    return Get-Content -LiteralPath $path -Raw
}

function Normalize-Remote([string] $value) {
    return ($value.Trim().TrimEnd('/') -replace '\.git$', '')
}

function Assert-Contains([string] $content, [string] $pattern, [string] $description) {
    if ($content -notmatch $pattern) {
        Fail $description
    }
}

$tracked = @(git ls-files)
if ($LASTEXITCODE -ne 0) { Fail 'git ls-files failed' }

Read-RequiredFile 'CONTRIBUTING.md' | Out-Null
Read-RequiredFile '.github/PULL_REQUEST_TEMPLATE.md' | Out-Null
Read-RequiredFile 'tests/frontend/dashboard.test.mjs' | Out-Null
$dependabot = Read-RequiredFile '.github/dependabot.yml'
Assert-Contains $dependabot 'package-ecosystem: nuget' 'Dependabot must monitor the NuGet test dependencies'
Assert-Contains $dependabot 'directory: "/tests/CFDServiceBlackbox\.Tests"' 'Dependabot directory must be the test project'
if ($dependabot -match 'directory:\s*["'']?/(?:src|$)') {
    Fail 'Dependabot must not monitor production or repository-wide dependencies'
}

$forbiddenTracked = $tracked | Where-Object {
    $_ -match '(^|/)(runtime|bin|obj)(/|$)' -or
    $_ -match '(^|/)blackbox\.config\.local\.json$'
}
if ($forbiddenTracked.Count -gt 0) {
    Fail ("forbidden generated or local files are tracked: " + ($forbiddenTracked -join ', '))
}

$remote = git remote get-url origin 2>$null
if ($LASTEXITCODE -ne 0) { Fail 'origin remote is missing' }
if ((Normalize-Remote $remote) -ne 'https://github.com/CodeCanvas-Ak/cfd-service-blackbox') {
    Fail 'origin remote is not the approved private repository'
}

$globalJson = Read-RequiredFile 'global.json' | ConvertFrom-Json
if ($globalJson.sdk.version -ne '8.0.423') { Fail 'global.json SDK version is not 8.0.423' }
if ($globalJson.sdk.allowPrerelease -ne $false) { Fail 'global.json must disallow prerelease SDKs' }

$options = Read-RequiredFile 'src/CFDServiceBlackbox/Configuration/BlackboxOptions.cs'
Assert-Contains $options 'public bool BlackboxEnabled \{ get; set; \}(?!\s*=)' 'source default blackbox_enabled must be false'
Assert-Contains $options 'public string TargetServiceBaseUrl \{ get; set; \} = string\.Empty;' 'source default target address must be empty'
Assert-Contains $options 'DefaultServerUrl = "http://127\.0\.0\.1:43120"' 'default listener must remain 127.0.0.1:43120'

$catalog = Read-RequiredFile 'src/CFDServiceBlackbox/Execution/BlackboxCaseCatalog.cs'
if (([regex]::Matches($catalog, 'new\(\s*"P0-0[1-8]"')).Count -ne 8) {
    Fail 'Foundation scenario must contain exactly eight registered P0 cases'
}
if (([regex]::Matches($catalog, 'new BlackboxScenarioDefinition')).Count -ne 7) {
    Fail 'scenario catalog must contain exactly seven registered scenarios'
}
if (([regex]::Matches($catalog, 'new\(\s*"P1-\d{2}"')).Count -ne 5) {
    Fail 'read-only scenario must contain exactly five registered P1 cases'
}
$models = Read-RequiredFile 'src/CFDServiceBlackbox/Models/BlackboxModels.cs'
Assert-Contains $models 'service\.blackbox\.foundation\.v1' 'registered Foundation scenario id is missing'
Assert-Contains $models 'service\.blackbox\.readonly\.v1' 'registered read-only scenario id is missing'
Assert-Contains $models 'service\.blackbox\.executor-readonly\.v1' 'registered Executor read-only scenario id is missing'
Assert-Contains $models 'service\.blackbox\.command-e2e\.v1' 'registered Command E2E scenario id is missing'
Assert-Contains $models 'service\.blackbox\.ai-readonly\.v1' 'registered AI read-only scenario id is missing'
Assert-Contains $models 'service\.blackbox\.conversation-readonly\.v1' 'registered conversation read-only scenario id is missing'
Assert-Contains $models 'service\.blackbox\.browser-readonly\.v1' 'registered browser read-only scenario id is missing'

$markdownFiles = Get-ChildItem -LiteralPath $repoRoot -Recurse -File -Filter '*.md' |
    Where-Object { $_.FullName -notmatch '[\\/](bin|obj|runtime|node_modules|dist)[\\/]' }
$missingLinks = [System.Collections.Generic.List[string]]::new()
$obsoletePathHits = [System.Collections.Generic.List[string]]::new()
foreach ($file in $markdownFiles) {
    $content = Get-Content -LiteralPath $file.FullName -Raw
    if ($content -match 'Copilot本机服务第三方黑盒测试基础清单-v0\.1') {
        $obsoletePathHits.Add($file.Name)
    }
    foreach ($match in [regex]::Matches($content, '\[[^\]]+\]\((?!https?://|mailto:|#)([^)]+)\)')) {
        $target = [Uri]::UnescapeDataString($match.Groups[1].Value.Split('#')[0])
        if ([string]::IsNullOrWhiteSpace($target)) { continue }
        $resolved = [IO.Path]::GetFullPath((Join-Path $file.DirectoryName $target))
        $resolvedParent = [IO.Path]::GetDirectoryName($resolved)
        if ($resolvedParent -eq $repoRoot -and
            [IO.Path]::GetFileName($resolved) -in @('NEXT_SESSION_HANDOFF.md', 'REPO_MAP.md')) {
            $obsoletePathHits.Add("$($file.Name) -> $target")
        }
        if (-not (Test-Path -LiteralPath $resolved)) {
            $missingLinks.Add("$($file.Name) -> $target")
        }
    }
}
if ($missingLinks.Count -gt 0) {
    Fail ('broken Markdown local links: ' + ($missingLinks -join '; '))
}
if ($obsoletePathHits.Count -gt 0) {
    Fail ('obsolete root-document links or paths found: ' + (($obsoletePathHits | Sort-Object -Unique) -join ', '))
}

$secretPatterns = @(
    'gh[pousr]_[A-Za-z0-9]{20,}',
    'github_pat_[A-Za-z0-9_]{20,}',
    '\bAKIA[0-9A-Z]{16}\b',
    '\bsk-[A-Za-z0-9]{20,}',
    '-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----',
    '(?i)\bBearer\s+[A-Za-z0-9._-]{20,}',
    '(?i)(?:test_device_id|device_id|x-device-mac)\s*["'']?\s*[:=]\s*["''](?!null|<|redacted|example|test)[^"'']{3,}["'']',
    '(?i)(?:api[_-]?key|provider[_-]?key|access[_-]?token|password|secret)\s*["'']?\s*[:=]\s*["''](?!null|<|redacted|example)[^"'']{8,}["'']'
)
$secretHits = [System.Collections.Generic.List[string]]::new()
foreach ($relativePath in $tracked) {
    $path = Join-Path $repoRoot $relativePath
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
    try { $content = Get-Content -LiteralPath $path -Raw -ErrorAction Stop } catch { continue }
    foreach ($pattern in $secretPatterns) {
        if ($content -match $pattern) {
            $secretHits.Add($relativePath)
            break
        }
    }
}
if ($secretHits.Count -gt 0) {
    Fail ('obvious secret-like material detected in tracked files: ' + (($secretHits | Sort-Object -Unique) -join ', '))
}

Write-Output "Repository hygiene passed: tracked=$($tracked.Count), markdown=$($markdownFiles.Count)"
