param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$testRoot = Join-Path $repoRoot 'tests\GeometryRegressionTests'
& dotnet build (Join-Path $testRoot 'GeometryRegressionTests.csproj') -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) { throw 'Geometry regression project failed to build.' }

& (Join-Path $testRoot "bin\$Configuration\net48\GeometryRegressionTests.exe")
if ($LASTEXITCODE -ne 0) { throw 'Geometry regression checks failed.' }
