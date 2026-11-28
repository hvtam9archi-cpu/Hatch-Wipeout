param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [ValidateRange(1, 20)]
    [int]$Runs = 5,
    [string]$Platform = 'x64',
    [string]$NuGetRoot
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$pluginPath = Join-Path $repoRoot "HatchWipeout\bin\$Platform\$Configuration\HatchWipeout.dll"
if (-not (Test-Path -LiteralPath $pluginPath)) {
    throw "Missing $pluginPath. Build the project before running this benchmark."
}

if ([string]::IsNullOrWhiteSpace($NuGetRoot)) {
    $assetsPath = Join-Path $repoRoot 'HatchWipeout\obj\project.assets.json'
    if (Test-Path -LiteralPath $assetsPath) {
        $assets = Get-Content -Raw -LiteralPath $assetsPath | ConvertFrom-Json
        $NuGetRoot = $assets.packageFolders.PSObject.Properties.Name | Select-Object -First 1
    }
}
if ([string]::IsNullOrWhiteSpace($NuGetRoot)) {
    $NuGetRoot = $env:NUGET_PACKAGES
}
if ([string]::IsNullOrWhiteSpace($NuGetRoot)) {
    $userProfile = [Environment]::GetFolderPath([Environment+SpecialFolder]::UserProfile)
    $NuGetRoot = Join-Path $userProfile '.nuget\packages'
}

$project = [xml](Get-Content -Raw -LiteralPath (Join-Path $repoRoot 'HatchWipeout\HatchWipeout.csproj'))
$apiPackage = $project.Project.ItemGroup.PackageReference | Where-Object { $_.Include -eq 'AutoCAD.NET' }
$apiVersion = [string]$apiPackage.Version
if ([string]::IsNullOrWhiteSpace($apiVersion)) { throw 'AutoCAD.NET package version is missing.' }
$coreAssembly = Join-Path $NuGetRoot "autocad.net.core\$apiVersion\lib\net47\AcCoreMgd.dll"
$modelAssembly = Join-Path $NuGetRoot "autocad.net.model\$apiVersion\lib\net47\AcDbMgd.dll"
foreach ($assemblyPath in @($coreAssembly, $modelAssembly, $pluginPath)) {
    if (-not (Test-Path -LiteralPath $assemblyPath)) {
        throw "Missing assembly: $assemblyPath"
    }
    [void][Reflection.Assembly]::LoadFrom($assemblyPath)
}

$segmentType = [HatchWipeout.Logic.Seg2d]
$openListType = [Type]::GetType('System.Collections.Generic.List`1')
$segmentListType = $openListType.MakeGenericType($segmentType)

function New-SegmentList {
    return ,([Activator]::CreateInstance($segmentListType))
}

function Get-FragmentHash($segments) {
    $result = [HatchWipeout.Logic.BoundaryEngine]::FragmentAtIntersections($segments)
    $builder = [Text.StringBuilder]::new()
    $culture = [Globalization.CultureInfo]::InvariantCulture
    foreach ($segment in $result) {
        [void]$builder.Append($segment.AX.ToString('R', $culture)).Append(',')
        [void]$builder.Append($segment.AY.ToString('R', $culture)).Append(',')
        [void]$builder.Append($segment.BX.ToString('R', $culture)).Append(',')
        [void]$builder.Append($segment.BY.ToString('R', $culture)).Append(';')
    }

    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes($builder.ToString())
        $hash = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '')
    }
    finally {
        $sha.Dispose()
    }

    return [PSCustomObject]@{ Count = $result.Count; Hash = $hash }
}

function Assert-FragmentResult($name, $segments, [int]$expectedCount, [string]$expectedHash) {
    $actual = Get-FragmentHash $segments
    if ($actual.Count -ne $expectedCount -or $actual.Hash -ne $expectedHash) {
        throw "$name failed. Count=$($actual.Count), Hash=$($actual.Hash)"
    }
    Write-Host "[PASS] $name ($($actual.Count) segments)"
}

function Measure-Fragment($name, $segments) {
    [GC]::Collect()
    [GC]::WaitForPendingFinalizers()
    $bestMilliseconds = [double]::MaxValue
    $outputCount = 0

    for ($run = 0; $run -lt $Runs; $run++) {
        $stopwatch = [Diagnostics.Stopwatch]::StartNew()
        $result = [HatchWipeout.Logic.BoundaryEngine]::FragmentAtIntersections($segments)
        $stopwatch.Stop()
        $bestMilliseconds = [Math]::Min($bestMilliseconds, $stopwatch.Elapsed.TotalMilliseconds)
        $outputCount = $result.Count
    }

    return [PSCustomObject]@{
        Case = $name
        Input = $segments.Count
        Output = $outputCount
        BestMs = [Math]::Round($bestMilliseconds, 2)
    }
}

$cross = New-SegmentList
[void]$cross.Add([HatchWipeout.Logic.Seg2d]::new(0, 0, 10, 10))
[void]$cross.Add([HatchWipeout.Logic.Seg2d]::new(0, 10, 10, 0))

$tJunction = New-SegmentList
[void]$tJunction.Add([HatchWipeout.Logic.Seg2d]::new(0, 0, 10, 0))
[void]$tJunction.Add([HatchWipeout.Logic.Seg2d]::new(5, 0, 5, 10))

$overlap = New-SegmentList
[void]$overlap.Add([HatchWipeout.Logic.Seg2d]::new(0, 0, 10, 0))
[void]$overlap.Add([HatchWipeout.Logic.Seg2d]::new(3, 0, 7, 0))

$randomSegments = New-SegmentList
$random = [Random]::new(1729)
for ($i = 0; $i -lt 500; $i++) {
    [void]$randomSegments.Add([HatchWipeout.Logic.Seg2d]::new(
        $random.NextDouble() * 1000,
        $random.NextDouble() * 1000,
        $random.NextDouble() * 1000,
        $random.NextDouble() * 1000))
}

Assert-FragmentResult 'Cross intersection' $cross 4 `
    '66D4C5CBB0F2592876A35A43085B572A23939BE1DD4C32D0AD59B4BEA2B11C04'
Assert-FragmentResult 'T-junction' $tJunction 3 `
    'E81D14DE141406FE1CF48923041170DDB988CEAD40F8C7ECB4CF22CB1D927130'
Assert-FragmentResult 'Collinear overlap' $overlap 4 `
    'E96DE1E03D7FCADBBA257910DF296BEA9D4361315DF30AFC311174753814D6CF'
Assert-FragmentResult 'Deterministic random set' $randomSegments 57233 `
    '4F40028E3C4AA8AC4D96036274FD414EF713FCB8D575A17724B73F11EE70270A'

$rectangles = New-SegmentList
for ($i = 0; $i -lt 2500; $i++) {
    $x = ($i % 50) * 20.0
    $y = [Math]::Floor($i / 50) * 20.0
    [void]$rectangles.Add([HatchWipeout.Logic.Seg2d]::new($x, $y, $x + 10, $y))
    [void]$rectangles.Add([HatchWipeout.Logic.Seg2d]::new($x + 10, $y, $x + 10, $y + 10))
    [void]$rectangles.Add([HatchWipeout.Logic.Seg2d]::new($x + 10, $y + 10, $x, $y + 10))
    [void]$rectangles.Add([HatchWipeout.Logic.Seg2d]::new($x, $y + 10, $x, $y))
}

$collinear = New-SegmentList
for ($i = 0; $i -lt 10000; $i++) {
    [void]$collinear.Add([HatchWipeout.Logic.Seg2d]::new($i, 0, $i + 1, 0))
}

$denseCross = New-SegmentList
for ($i = 0; $i -lt 250; $i++) {
    $y = -1000.0 + $i * 8.0
    [void]$denseCross.Add([HatchWipeout.Logic.Seg2d]::new(-1000, $y, 1000, -$y))
}

@(
    Measure-Fragment 'Sparse rectangles' $rectangles
    Measure-Fragment 'Collinear chain' $collinear
    Measure-Fragment 'Dense crossings' $denseCross
) | Format-Table -AutoSize

Write-Host 'Note: Boundary walk and Hatch/Wipeout creation must be tested inside AutoCAD.'
