[CmdletBinding()]
param(
    [string]$DeviceIdentityPath = (Join-Path $env:LOCALAPPDATA 'CopilotForDesign\Revit\User\device_id.txt'),
    [string]$ConfigPath = (Join-Path (Split-Path -Parent $PSScriptRoot) 'blackbox.config.local.json')
)

$ErrorActionPreference = 'Stop'

function Assert-ApprovedPath {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$ExpectedPath,
        [Parameter(Mandatory = $true)][string]$Label
    )

    $resolved = [IO.Path]::GetFullPath($Path)
    $expected = [IO.Path]::GetFullPath($ExpectedPath)
    if (-not [string]::Equals($resolved, $expected, [StringComparison]::OrdinalIgnoreCase)) {
        throw "$Label must use the approved fixed path."
    }
    return $resolved
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$approvedIdentityPath = Join-Path $env:LOCALAPPDATA 'CopilotForDesign\Revit\User\device_id.txt'
$approvedConfigPath = Join-Path $repoRoot 'blackbox.config.local.json'
$identityPath = Assert-ApprovedPath -Path $DeviceIdentityPath -ExpectedPath $approvedIdentityPath -Label 'Device identity'
$localConfigPath = Assert-ApprovedPath -Path $ConfigPath -ExpectedPath $approvedConfigPath -Label 'Local blackbox configuration'

if (-not (Test-Path -LiteralPath $identityPath -PathType Leaf)) {
    throw 'The approved per-user device identity file was not found.'
}
if (-not (Test-Path -LiteralPath $localConfigPath -PathType Leaf)) {
    throw 'blackbox.config.local.json was not found.'
}

$deviceIdentity = (Get-Content -LiteralPath $identityPath -Raw).Trim()
if ([string]::IsNullOrWhiteSpace($deviceIdentity) -or
    $deviceIdentity.Length -gt 128 -or
    $deviceIdentity.IndexOfAny([char[]]@(0, 9, 10, 13)) -ge 0) {
    throw 'The device identity is not valid for the fixed blackbox configuration contract.'
}

$config = Get-Content -LiteralPath $localConfigPath -Raw | ConvertFrom-Json
if ($null -eq $config.PSObject.Properties['test_device_id']) {
    throw 'The local blackbox configuration does not define test_device_id.'
}

$config.test_device_id = $deviceIdentity
$temporaryPath = "$localConfigPath.partial"
$utf8NoBom = [Text.UTF8Encoding]::new($false)

try {
    [IO.File]::WriteAllText($temporaryPath, (($config | ConvertTo-Json -Depth 16) + [Environment]::NewLine), $utf8NoBom)
    $verified = Get-Content -LiteralPath $temporaryPath -Raw | ConvertFrom-Json
    if (-not [string]::Equals([string]$verified.test_device_id, $deviceIdentity, [StringComparison]::Ordinal)) {
        throw 'The staged local configuration did not preserve the device identity.'
    }

    Move-Item -LiteralPath $temporaryPath -Destination $localConfigPath -Force
}
finally {
    Remove-Item -LiteralPath $temporaryPath -Force -ErrorAction SilentlyContinue
}

Write-Output 'LOCAL_TEST_DEVICE_IDENTITY_UPDATED'
