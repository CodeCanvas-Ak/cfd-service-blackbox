[CmdletBinding()]
param(
    [string] $VulnerabilityReportPath,
    [switch] $RequireVulnerabilityReport
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$exceptionsPath = Join-Path $repoRoot 'docs/security/dependency-exceptions.json'
$exceptions = Get-Content -LiteralPath $exceptionsPath -Raw | ConvertFrom-Json
if ($exceptions.schema_version -ne 1) { throw 'Unsupported dependency exception schema.' }
$now = [DateTimeOffset]::UtcNow
foreach ($exception in @($exceptions.exceptions)) {
    foreach ($field in @('advisory_id', 'component', 'impact', 'compensating_controls', 'owner', 'expires_at_utc')) {
        if ([string]::IsNullOrWhiteSpace([string]$exception.$field)) {
            throw "Dependency exception is missing $field."
        }
    }
    $expiry = [DateTimeOffset]::Parse([string]$exception.expires_at_utc)
    if ($expiry.Offset -ne [TimeSpan]::Zero -or $expiry -le $now) {
        throw "Dependency exception is expired or not UTC: $($exception.advisory_id)"
    }
}

if ([string]::IsNullOrWhiteSpace($VulnerabilityReportPath)) {
    if ($RequireVulnerabilityReport) {
        throw 'A formal release requires an approved vulnerability report.'
    }
    Write-Output 'Supply-chain policy passed without a vulnerability report; candidate-only mode.'
    exit 0
}
if (-not (Test-Path -LiteralPath $VulnerabilityReportPath -PathType Leaf)) {
    throw "Vulnerability report not found: $VulnerabilityReportPath"
}
$report = Get-Content -LiteralPath $VulnerabilityReportPath -Raw | ConvertFrom-Json
foreach ($finding in @($report.findings)) {
    if ([string]$finding.severity -notin @('high', 'critical')) { continue }
    $waiver = @($exceptions.exceptions) | Where-Object {
        $_.advisory_id -eq $finding.advisory_id -and $_.component -eq $finding.component
    } | Select-Object -First 1
    if (-not $waiver) {
        throw "Unwaived high-severity dependency finding: $($finding.advisory_id) $($finding.component)"
    }
}
Write-Output 'Supply-chain policy passed: no unwaived high-severity findings.'
