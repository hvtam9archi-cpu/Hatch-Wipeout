param(
    [string]$CoreConsole = 'C:\Program Files\Autodesk\AutoCAD 2023\accoreconsole.exe',
    [string]$PluginDll,
    [string]$OutputDirectory,
    [ValidateRange(15, 300)]
    [int]$TimeoutSeconds = 120
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path -LiteralPath $CoreConsole)) { throw "Core Console not found: $CoreConsole" }
if ([string]::IsNullOrWhiteSpace($PluginDll)) {
    $PluginDll = Join-Path $repoRoot 'HatchWipeout\bin\x64\Release\HatchWipeout.dll'
}
if (-not (Test-Path -LiteralPath $PluginDll)) { throw 'Build Release x64 before running this test.' }
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $env:TEMP ('HatchWipeout-Portability-' + [guid]::NewGuid().ToString('N'))
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Use a new output directory to keep every test run isolated.' }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null

function ConvertTo-LispPath([string]$Path) {
    return ([IO.Path]::GetFullPath($Path)).Replace('\', '/')
}

function Invoke-CoreTest([string]$Name, [string[]]$Lines, [string]$ExpectedMarker, [string]$InputDrawing) {
    $script = Join-Path $OutputDirectory "$Name.scr"
    $stdout = Join-Path $OutputDirectory "$Name.stdout.log"
    $stderr = Join-Path $OutputDirectory "$Name.stderr.log"
    $profile = Join-Path $OutputDirectory "$Name-profile"
    $userId = 'HatchWipeoutPortability_' + [guid]::NewGuid().ToString('N')
    [IO.File]::WriteAllLines($script, (@($Lines) + @('_.QUIT', '_Y', '')), [Text.UTF8Encoding]::new($false))
    $arguments = @('/s', ('"' + $script + '"'), '/product', 'ACAD', '/l', 'en-US',
        '/isolate', $userId, ('"' + $profile + '"'))
    if ($InputDrawing) { $arguments += @('/i', ('"' + $InputDrawing + '"')) }
    Write-Host "Running native AutoCAD portability phase: $Name"
    $process = Start-Process -FilePath $CoreConsole -ArgumentList $arguments -WindowStyle Hidden `
        -WorkingDirectory $OutputDirectory -RedirectStandardOutput $stdout -RedirectStandardError $stderr -PassThru
    # Retain the native handle so Windows PowerShell can obtain ExitCode after exit.
    $null = $process.Handle
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
        while (-not $process.WaitForExit(1000)) {
            if ([DateTime]::UtcNow -ge $deadline) {
                $process.Kill()
                $process.WaitForExit()
                throw "Core Console timed out in $Name. Logs: $OutputDirectory"
            }
        }
        $process.WaitForExit()
        $log = [IO.File]::ReadAllText($stdout, [Text.Encoding]::Unicode)
        # Match an emitted marker line, not the Lisp expression echoed by AutoCAD.
        if ($process.ExitCode -ne 0 -or $log -notmatch ('(?m)^' + [regex]::Escape($ExpectedMarker) + '\r?$')) {
            Write-Host (($log -split '\r?\n' | Select-Object -Last 35) -join [Environment]::NewLine)
            throw "Portability phase $Name failed (exit $($process.ExitCode)). Logs: $OutputDirectory"
        }
        Write-Host "[PASS] $Name"
    }
    finally {
        $process.Dispose()
    }
}

$fixture = Join-Path $OutputDirectory 'portable.dwg'
$writer = ConvertTo-LispPath (Join-Path $repoRoot 'tests\Portability\CreateFixture.lsp')
$reader = ConvertTo-LispPath (Join-Path $repoRoot 'tests\Portability\VerifyFixture.lsp')
$plugin = ConvertTo-LispPath $PluginDll
$drawing = ConvertTo-LispPath $fixture

Invoke-CoreTest 'create' @('_.NETLOAD', ('"' + $plugin + '"'),
    ('(load "' + $writer + '")'), ('(hw:create-fixture "' + $drawing + '")')) `
    'HATCHWIPEOUT_PORTABILITY_CREATED' ''

# The reader's folder contains only the DWG; no plugin DLL, bundle or auxiliary image is copied.
$share = Join-Path $OutputDirectory 'recipient'
New-Item -ItemType Directory -Path $share | Out-Null
$recipientDrawing = Join-Path $share 'portable.dwg'
Copy-Item -LiteralPath $fixture -Destination $recipientDrawing
$readLines = @(('(load "' + $reader + '")'), '(hw:verify-fixture)')
Invoke-CoreTest 'read-without-plugin' $readLines 'HATCHWIPEOUT_PORTABILITY_VERIFIED_WITHOUT_PLUGIN' $recipientDrawing
Invoke-CoreTest 'reopen-after-native-edit' $readLines 'HATCHWIPEOUT_PORTABILITY_VERIFIED_WITHOUT_PLUGIN' $recipientDrawing
Write-Host "[PASS] Native HATCH/WIPEOUT survived save, plugin-free open/edit/save and another reopen. Fixture: $recipientDrawing"
