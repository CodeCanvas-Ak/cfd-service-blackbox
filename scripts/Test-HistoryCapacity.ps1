[CmdletBinding()]
param(
    [ValidateSet('1000', '10000')]
    [string[]]$Sizes = @('1000', '10000')
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$previousSizes = $env:CFD_HISTORY_CAPACITY_SIZES
try {
    $env:CFD_HISTORY_CAPACITY_SIZES = $Sizes -join ','
    & dotnet test `
        (Join-Path $repositoryRoot 'tests\CFDServiceBlackbox.Tests\CFDServiceBlackbox.Tests.csproj') `
        -c Release `
        --filter 'FullyQualifiedName~BlackboxHistoryTests.History_capacity_benchmark_is_opt_in_and_repeatable' `
        --logger 'console;verbosity=detailed'
    if ($LASTEXITCODE -ne 0) {
        throw "History capacity benchmark failed with exit code $LASTEXITCODE."
    }
}
finally {
    $env:CFD_HISTORY_CAPACITY_SIZES = $previousSizes
}
