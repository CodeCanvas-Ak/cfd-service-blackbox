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
$version = (Read-RequiredFile 'VERSION').Trim()
if ($version -notmatch '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$') {
    Fail 'VERSION must be valid SemVer 2.0.0'
}
foreach ($requiredPath in @(
    'CHANGELOG.md',
    'SECURITY.md',
    'Directory.Build.props',
    'docs/operations/RELEASE.md',
    'docs/operations/COMPATIBILITY_MATRIX.md',
    'docs/operations/RUNTIME_BACKUP_RESTORE.md',
    'docs/operations/INCIDENT_RESPONSE.md',
    'docs/operations/RUNBOOK.md',
    'docs/operations/STATUS_PORTAL.md',
    'deploy/iis/CFDServiceBlackbox.StatusPortal.web.config.example',
    'docs/operations/BACKUP_RESTORE.md',
    'docs/operations/RELEASE_ROLLBACK.md',
    'docs/ARCHITECTURE.md',
    'docs/API_COMPATIBILITY.md',
    'docs/DATA_RETENTION.md',
    'docs/adr/README.md',
    'docs/adr/TEMPLATE.md',
    'docs/security/THREAT_MODEL.md',
    'docs/security/SUPPLY_CHAIN.md',
    'docs/security/dependency-exceptions.json',
    '.github/workflows/dependency-governance.yml',
    'scripts/Test-ReleaseVersion.ps1',
    'scripts/Publish-InternalRelease.ps1',
    'scripts/Invoke-PackagedPersistenceMigration.ps1',
    'scripts/Invoke-PersistenceMigration.ps1',
    'scripts/New-CFDRuntimeBackup.ps1',
    'scripts/Test-CFDRuntimeBackup.ps1',
    'scripts/Restore-CFDRuntimeBackup.ps1',
    'scripts/Test-RuntimeRecoveryTools.ps1',
    'scripts/Test-CleanInstallFixture.ps1',
    'scripts/Test-UpdateRollbackFixture.ps1',
    'scripts/New-ManualAcceptanceEvidence.ps1',
    'scripts/Test-ManualAcceptanceEvidence.ps1',
    'scripts/Publish-CFDStatusPortal.ps1',
    'scripts/Test-CFDStatusPortalDeployment.ps1',
    'scripts/Test-StatusPortalDeploymentTools.ps1',
    'scripts/New-SupplyChainInventory.ps1',
    'scripts/Test-SupplyChainPolicy.ps1',
    'frontend/public/ai-credentials.html',
    'frontend/public/ai-credentials.js',
    'frontend/public/ai-credentials.css'
)) {
    Read-RequiredFile $requiredPath | Out-Null
}
$contributing = Read-RequiredFile 'CONTRIBUTING.md'
Assert-Contains $contributing 'npm run test:e2e --prefix \.\\frontend' 'CONTRIBUTING standard frontend gate must include Playwright E2E'
Assert-Contains $contributing 'npm run build --prefix \.\\status-portal' 'CONTRIBUTING standard gate must include the status portal build'
Assert-Contains $contributing 'Test-StatusPortalDeploymentTools\.ps1' 'CONTRIBUTING standard gate must include status portal deployment tool tests'
$qualityWorkflow = Read-RequiredFile '.github/workflows/quality.yml'
Assert-Contains $qualityWorkflow 'Test-StatusPortalDeploymentTools\.ps1' 'quality workflow must run the status portal deployment tools offline test'
$statusPortalProject = Read-RequiredFile 'src/CFDServiceBlackbox.StatusPortal/CFDServiceBlackbox.StatusPortal.csproj'
Assert-Contains $statusPortalProject 'EnsureStatusPortalFrontendProductionBuild' 'status portal build must fail when its production frontend is missing'
$statusPortalProgram = Read-RequiredFile 'src/CFDServiceBlackbox.StatusPortal/Program.cs'
Assert-Contains $statusPortalProgram 'UseUrls\("http://127\.0\.0\.1:43121"\)' 'status portal listener must remain fixed to loopback 43121'
Assert-Contains $statusPortalProgram 'BaseAddress = new Uri\("http://127\.0\.0\.1:43120"' 'status portal backend client must remain fixed to loopback 43120'
foreach ($handlerBoundary in @('AllowAutoRedirect = false', 'UseCookies = false', 'UseProxy = false')) {
    Assert-Contains $statusPortalProgram ([regex]::Escape($handlerBoundary)) "status portal backend client boundary is missing: $handlerBoundary"
}
$statusPortalSourceFiles = Get-ChildItem -LiteralPath (Join-Path $repoRoot 'status-portal/src') -Recurse -File |
    Where-Object { $_.Extension -in @('.ts', '.tsx') }
$forbiddenStatusPortalImports = [System.Collections.Generic.List[string]]::new()
# The portal owns the fixed quick-test proxy, including its sanitized
# /api/runs/{run_id} detail lookup; that route is intentionally not the
# frontend's general run/schedule control API.
foreach ($sourceFile in $statusPortalSourceFiles) {
    $sourceContent = Get-Content -LiteralPath $sourceFile.FullName -Raw
    if ($sourceContent -match '(?i)(?:frontend[/\\]src|blackboxApi|useSchedules|useAcceptanceBatches|useRuns|api/control-capability|api/schedules|api/acceptance-batches)') {
        $forbiddenStatusPortalImports.Add($sourceFile.FullName.Substring($repoRoot.Length + 1))
    }
}
if ($forbiddenStatusPortalImports.Count -gt 0) {
    Fail ('status portal source crossed the read-only frontend boundary: ' + ($forbiddenStatusPortalImports -join ', '))
}
$statusPortalProxy = Read-RequiredFile 'deploy/iis/CFDServiceBlackbox.StatusPortal.web.config.example'
try {
    $parsedStatusPortalProxy = [xml]$statusPortalProxy
} catch {
    Fail 'status portal IIS/ARR example must be well-formed XML'
}
Assert-Contains $statusPortalProxy 'allowUnlisted="false"' 'status portal IIS/ARR example must fail closed for unlisted networks'
Assert-Contains $statusPortalProxy '<caching enabled="false" enableKernelCache="false"' 'status portal IIS/ARR example must disable proxy and kernel caching'
Assert-Contains $statusPortalProxy '__APPROVED_PORTAL_HOST_REGEX__' 'status portal IIS/ARR example must retain the approved host regex placeholder'
Assert-Contains $statusPortalProxy '__APPROVED_IPV4_NETWORK__' 'status portal IIS/ARR example must retain the approved network placeholder'
Assert-Contains $statusPortalProxy '__APPROVED_IPV4_MASK__' 'status portal IIS/ARR example must retain the approved network mask placeholder'
Assert-Contains $statusPortalProxy 'url="http://127\.0\.0\.1:43121/' 'status portal IIS/ARR upstream must remain the loopback portal'
if ($statusPortalProxy -match '<action\s+type="Rewrite"[\s\S]*?url="http://127\.0\.0\.1:43120') {
    Fail 'status portal IIS/ARR example must never proxy the control plane'
}
$credentialPage = Read-RequiredFile 'frontend/public/ai-credentials.html'
$credentialScript = Read-RequiredFile 'frontend/public/ai-credentials.js'
Assert-Contains $credentialPage '<script src="/ai-credentials\.js" defer></script>' 'credential page must load its script as an external same-origin asset'
Assert-Contains $credentialPage '<link rel="stylesheet" href="/ai-credentials\.css"' 'credential page must load its stylesheet as an external same-origin asset'
Assert-Contains $credentialScript '/api/control-capability' 'credential page must acquire the local write capability before saving'
Assert-Contains $credentialScript '/api/ai-credentials' 'credential page must use the fixed control-plane credential endpoint'
foreach ($forbiddenCredentialStorage in @('localStorage', 'sessionStorage', 'postMessage', 'location.hash')) {
    if ($credentialScript -match [regex]::Escape($forbiddenCredentialStorage)) {
        Fail "credential page must not use browser storage or cross-window transport: $forbiddenCredentialStorage"
    }
}
foreach ($checkKey in @(
    'service-entry',
    'install-update',
    'agent-command',
    'executor',
    'command-isolation',
    'ai-session',
    'skill-package'
)) {
    Assert-Contains $statusPortalProxy ([regex]::Escape($checkKey)) "status portal IIS/ARR example is missing fixed check key: $checkKey"
}
& (Join-Path $repoRoot 'scripts/Test-ReleaseVersion.ps1') | Out-Null
$dependabot = Read-RequiredFile '.github/dependabot.yml'
Assert-Contains $dependabot 'package-ecosystem: nuget' 'Dependabot must monitor the NuGet test dependencies'
Assert-Contains $dependabot 'directory: "/tests/CFDServiceBlackbox\.Tests"' 'Dependabot directory must be the test project'
Assert-Contains $dependabot 'directory: "/tests/CFDServiceBlackbox\.StatusPortal\.Tests"' 'Dependabot directory must include the status portal test project'
Assert-Contains $dependabot 'package-ecosystem: npm' 'Dependabot must monitor frontend npm dependencies'
Assert-Contains $dependabot 'directory: "/frontend"' 'Dependabot npm directory must be frontend'
Assert-Contains $dependabot 'directory: "/status-portal"' 'Dependabot npm directory must include the status portal'
Assert-Contains $dependabot 'package-ecosystem: github-actions' 'Dependabot must monitor GitHub Actions'
Assert-Contains $dependabot 'directory: "/"' 'Dependabot GitHub Actions directory must be repository root'
$workflowFiles = Get-ChildItem -LiteralPath (Join-Path $repoRoot '.github/workflows') -File -Filter '*.yml'
foreach ($workflowFile in $workflowFiles) {
    foreach ($line in Get-Content -LiteralPath $workflowFile.FullName) {
        if ($line -match '^\s*uses:\s*[^\s@]+@([^\s#]+)' -and $Matches[1] -notmatch '^[0-9a-f]{40}$') {
            Fail "GitHub Action must use a full 40-character commit SHA: $($workflowFile.Name): $($line.Trim())"
        }
    }
}
& (Join-Path $repoRoot 'scripts/Test-SupplyChainPolicy.ps1') | Out-Null

$forbiddenTracked = $tracked | Where-Object {
    $_ -match '(^|/)(runtime|bin|obj)(/|$)' -or
    $_ -match '^wwwroot/' -or
    $_ -eq 'tests/frontend/dashboard.test.mjs' -or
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
Assert-Contains $options 'ApprovedTargetUrl = "http://XZA000766616\.lhwork\.net"' 'approved target must use the formal FQDN on default HTTP 80'
if ($options -match 'ExpectedExecutorVersion|CurrentExecutorVersion') {
    Fail 'active options must not fix an Executor version'
}
if ($options -match '10\.30\.1\.106|AllowAiTests|AllowBrowserTests|TestConversationId') {
    Fail 'obsolete target or AI/conversation/browser execution controls remain in active options'
}

$catalog = Read-RequiredFile 'src/CFDServiceBlackbox/Execution/BlackboxCaseCatalog.cs'
if (([regex]::Matches($catalog, 'new\("F3-P\d{3}-')).Count -ne 9) {
    Fail 'Foundation v3 public scenario plus frozen suite compatibility cases must total nine fixed cases'
}
if (([regex]::Matches($catalog, '(?m)^\s*Scenario\(BlackboxScenarioIds\.')).Count -ne 12) {
    Fail 'scenario catalog must contain exactly twelve registered 2.0.6/plan2 scenarios'
}
Assert-Contains $catalog 'AcceptanceSuiteCases \{ get; \} =\s*\[\.\. FoundationCases, \.\. AcceptanceSuiteCompatibilityFoundationCases, \.\. ReleaseContractCases, \.\. CommandReadOnlyCases\]' 'acceptance suite must retain the frozen 46-case shape while the production Runner blocks its authenticated-browser surface'
Assert-Contains $catalog '\[BlackboxScenarioIds\.Foundation, BlackboxScenarioIds\.ReleaseContract, BlackboxScenarioIds\.ExecutorReadOnly, BlackboxScenarioIds\.CommandReadOnly\]' 'acceptance suite must identify the four mainline scenario groups'
Assert-Contains $catalog '\{"software":"Revit"\}' 'Registry request must keep the fixed Revit request body'
Assert-Contains $catalog 'ReadOnlyCommandId' 'Command execution must keep the fixed registered read-only Command id'
Assert-Contains $catalog '/static/updates/revit/production/2\.0\.11/' 'Release contract must include the static update bypass rejection'
Assert-Contains $catalog '/api/update/check\?software=revit&amp;current_version=2\.0\.10&amp;channel=production|/api/update/check\?software=revit&current_version=2\.0\.10&channel=production' 'Release contract must include the production update check'
Assert-Contains $catalog 'AiCommandOrchestrationCases' 'fixed AI-to-Command orchestration scenario is missing'
Assert-Contains $catalog 'ArtifactKind: BlackboxArtifactKind\.SkillPackageZip' 'skill package scenario must keep streaming ZIP validation'
Assert-Contains $catalog 'AgentCommandSurfaceCases' 'plan2 Agent/Command external surface scenario is missing'
Assert-Contains $catalog 'CommandConcurrencyCases' 'plan2 same-device Command concurrency scenario is missing'
$monitorScript = Read-RequiredFile 'scripts/Invoke-CFDBlackboxMonitor.ps1'
$backendStarter = Read-RequiredFile 'Start-CFDServiceBlackboxBackend.ps1'
$unifiedStarter = Read-RequiredFile 'Start-CFDServiceBlackbox.ps1'
$monitorTest = Read-RequiredFile 'scripts/Test-CFDBlackboxMonitor.ps1'
$webSocketScript = Read-RequiredFile 'scripts/Invoke-CFDWebSocketProbe.ps1'
$webSocketTest = Read-RequiredFile 'scripts/Test-CFDWebSocketProbe.ps1'
Assert-Contains $monitorScript "ValidateSet\('monitor-suite-v1'\)" 'fixed monitor profile allowlist is missing'
Assert-Contains $monitorScript 'service\.blackbox\.release-contract\.v1' 'monitor profile must cover canonical Setup and Update downloads'
Assert-Contains $monitorScript 'service\.blackbox\.ai-command-orchestration\.v1' 'monitor profile must use fixed AI-to-Command orchestration'
Assert-Contains $backendStarter 'AuthenticatedBrowserProfileDir' 'backend starter must accept the authenticated browser profile path'
Assert-Contains $unifiedStarter 'AuthenticatedBrowserProfileDir' 'unified starter must propagate the authenticated browser profile path'
Assert-Contains $backendStarter 'GetFolderPath\(\[Environment\+SpecialFolder\]::LocalApplicationData\)' 'backend starter must recover the approved local authenticated profile from a fresh shell'
Assert-Contains $backendStarter 'profile_configured -eq \$true' 'backend starter must only adopt the local profile when the redacted monitor status confirms it is configured'
Assert-Contains $backendStarter 'CFDServiceBlackbox\\AuthMonitorProfile' 'backend starter must use the fixed local profile directory'
Assert-Contains $webSocketScript "ValidateSet\('Audit'\)" 'WebSocket authority allowlist must contain only the canonical target alias'
Assert-Contains $webSocketScript "Audit = 'XZA000766616\.lhwork\.net'" 'WebSocket authority must resolve to the canonical FQDN'
if ($webSocketScript -match "Product\s*=\s*'XZA000766616'" -or $webSocketScript -match "ValidateSet\([^\r\n]*'Product'") {
    Fail 'historical short-host WebSocket authority remains selectable'
}
Assert-Contains $webSocketScript "ValidateSet\('Executor', 'Client'\)" 'WebSocket endpoint allowlist is missing'
if ($catalog -match '请只回复|AllowBrowserTests|AllowAiTests') {
    Fail 'obsolete free-form Prompt, browser, or AI execution controls remain active'
}
$models = Read-RequiredFile 'src/CFDServiceBlackbox/Models/BlackboxModels.cs'
Assert-Contains $models 'HistoricalFoundationV1 = "service\.blackbox\.foundation\.v1"' 'historical Foundation v1 evidence id must remain identifiable'
Assert-Contains $models 'HistoricalFoundationV2 = "service\.blackbox\.foundation\.v2"' 'historical Foundation v2 evidence id must remain identifiable'
Assert-Contains $models 'HistoricalExecutorReadOnlyV2 = "service\.blackbox\.executor-readonly\.v2"' 'historical Executor v2 evidence id must remain identifiable'
Assert-Contains $models 'HistoricalCommandReadOnlyV2 = "service\.blackbox\.command-readonly\.v2"' 'historical Command v2 evidence id must remain identifiable'
Assert-Contains $models 'HistoricalAcceptanceSuiteV1 = "service\.blackbox\.acceptance-suite\.v1"' 'historical acceptance suite v1 evidence id must remain identifiable'
Assert-Contains $models 'HistoricalSseNegativeV1 = "service\.blackbox\.sse-negative\.v1"' 'historical SSE v1 evidence id must remain identifiable'
Assert-Contains $models 'Foundation = "service\.blackbox\.foundation\.v3"' 'registered Foundation v3 scenario id is missing'
Assert-Contains $models 'ReleaseContract = "service\.blackbox\.release-contract\.v1"' 'registered Release contract v1 scenario id is missing'
Assert-Contains $models 'ExecutorReadOnly = "service\.blackbox\.executor-readonly\.v3"' 'registered Executor read-only v3 scenario id is missing'
Assert-Contains $models 'CommandReadOnly = "service\.blackbox\.command-readonly\.v3"' 'registered Command read-only v3 scenario id is missing'
Assert-Contains $models 'AcceptanceSuite = "service\.blackbox\.acceptance-suite\.v2"' 'registered acceptance suite v2 scenario id is missing'
Assert-Contains $models 'SseNegative = "service\.blackbox\.sse-negative\.v2"' 'registered SSE negative v2 scenario id is missing'
Assert-Contains $models 'AiCommandOrchestration = "service\.blackbox\.ai-command-orchestration\.v1"' 'registered AI-to-Command orchestration v1 scenario id is missing'
Assert-Contains $models 'RevitCommandSkillPackage = "service\.blackbox\.revit-command-skill-package\.v1"' 'registered Revit Command skill package v1 scenario id is missing'
Assert-Contains $models 'AiConnectivity = "service\.blackbox\.ai-service-connectivity\.v1"' 'registered AI service connectivity scenario id is missing'

$scheduleModels = Read-RequiredFile 'src/CFDServiceBlackbox/Scheduling/BlackboxScheduleModels.cs'
$scheduleService = Read-RequiredFile 'src/CFDServiceBlackbox/Scheduling/BlackboxScheduleService.cs'
$program = Read-RequiredFile 'src/CFDServiceBlackbox/Program.cs'
$scheduleApi = Read-RequiredFile 'frontend/src/api/blackboxApi.ts'
Assert-Contains $options 'public bool SchedulerEnabled \{ get; set; \}(?!\s*=)' 'source default scheduler_enabled must remain false'
Assert-Contains $scheduleModels 'public sealed class BlackboxScheduleUpdateRequest' 'controlled schedule update request is missing'
$scheduleUpdateRequest = [regex]::Match(
    $scheduleModels,
    'public sealed class BlackboxScheduleUpdateRequest[\s\S]*?(?=public sealed record BlackboxScheduleUpdateResult)'
).Value
if ([string]::IsNullOrWhiteSpace($scheduleUpdateRequest)) {
    Fail 'controlled schedule update request body could not be isolated'
}
foreach ($field in @('enabled', 'cadence', 'time_local')) {
    Assert-Contains $scheduleUpdateRequest ('\[JsonPropertyName\("' + [regex]::Escape($field) + '"\)\]') "schedule update field is missing: $field"
}
Assert-Contains $scheduleModels 'ScheduleId = "automated-suite-v1"' 'current fixed schedule id is missing'
Assert-Contains $scheduleModels 'PlanId = "automated-suite\.v1"' 'current fixed schedule plan is missing'
Assert-Contains $scheduleModels 'ScenarioId = BlackboxScenarioIds\.FullCheckSuite' 'current fixed schedule must target the full check suite'
foreach ($cadence in @('Daily = "DAILY"', 'Weekdays = "WEEKDAYS"', 'HourlyWeekdays = "HOURLY_WEEKDAYS"')) {
    Assert-Contains $scheduleModels ([regex]::Escape($cadence)) "fixed schedule cadence is missing: $cadence"
}
Assert-Contains $scheduleService 'ConfiguredAtUtc = _clock\.GetUtcNow\(\)' 'schedule updates must prevent backfilling an already due occurrence'
Assert-Contains $program 'MapPut\("/api/schedules/\{scheduleId\}"' 'controlled schedule update endpoint is missing'
Assert-Contains $program 'MapDelete\("/api/schedules/\{scheduleId\}/authorization"' 'controlled schedule authorization revoke endpoint is missing'
Assert-Contains $program 'MapPost\("/api/schedules/\{scheduleId\}/resume"' 'controlled schedule resume endpoint is missing'
Assert-Contains $program 'MapGet\("/api/schedules/\{scheduleId\}/occurrences"' 'controlled schedule occurrence endpoint is missing'
foreach ($post in [regex]::Matches($program, 'MapPost\("/api/schedules/[^"\r\n]*"')) {
    if ($post.Value -notmatch '/resume"$') {
        Fail "schedule API must not expose an immediate-run POST endpoint: $($post.Value)"
    }
}
Assert-Contains $scheduleApi 'method: "PUT"' 'frontend schedule writes must use the controlled PUT endpoint'
if ($scheduleUpdateRequest -match 'JsonPropertyName\("(?:url|endpoint|headers?|body|command_id|prompt|cron|scenario_ids)"\)') {
    Fail 'schedule update contract contains an arbitrary request or scenario-array field'
}

$markdownFiles = Get-ChildItem -LiteralPath $repoRoot -Recurse -File -Filter '*.md' |
    Where-Object { $_.FullName -notmatch '[\\/](artifacts|publish|TestResults|coverage|output|bin|obj|runtime|node_modules|dist|test-results)[\\/]' }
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
