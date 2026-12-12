<#
.SYNOPSIS
    Builds SmartAutoRotate.exe from C# source using the built-in .NET Framework 4.x x64 compiler.
#>

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcDir = Join-Path $root 'src'
$outExe = Join-Path $root 'SmartAutoRotate.exe'

$fxDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fxDir 'csc.exe'
$winMdDir = 'C:\Windows\System32\WinMetadata'

if (-not (Test-Path -LiteralPath $csc)) {
    throw "C# compiler not found at: $csc"
}

$winDevices = Join-Path $winMdDir 'Windows.Devices.winmd'
$winFoundation = Join-Path $winMdDir 'Windows.Foundation.winmd'
if (-not (Test-Path -LiteralPath $winDevices) -or -not (Test-Path -LiteralPath $winFoundation)) {
    throw "Required Windows WinMetadata files not found in: $winMdDir"
}

# Stop running instance if locked before overwriting
$running = Get-Process -Name 'SmartAutoRotate' -ErrorAction SilentlyContinue
if ($running) {
    Write-Host "Stopping running SmartAutoRotate process before build..." -ForegroundColor Yellow
    $running | Stop-Process -Force
    Start-Sleep -Milliseconds 500
}

$sources = Get-ChildItem -Path $srcDir -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }
if (-not $sources -or $sources.Count -eq 0) {
    throw "No .cs source files found in $srcDir"
}

$refs = @(
    "$fxDir\System.dll",
    "$fxDir\System.Drawing.dll",
    "$fxDir\System.Windows.Forms.dll",
    "$fxDir\System.Runtime.Serialization.dll",
    "$fxDir\System.Runtime.dll",
    "$fxDir\System.Runtime.WindowsRuntime.dll",
    "$fxDir\System.Runtime.InteropServices.WindowsRuntime.dll",
    $winDevices,
    $winFoundation
)

$args = @(
    '/nologo',
    '/target:winexe',
    '/platform:x64',
    '/optimize+',
    "/out:$outExe"
)
foreach ($r in $refs) {
    $args += "/r:$r"
}
$args += $sources

Write-Host "Compiling SmartAutoRotate.exe..." -ForegroundColor Cyan
$output = & $csc @args 2>&1
if ($LASTEXITCODE -ne 0) {
    $output | ForEach-Object { Write-Host $_ -ForegroundColor Red }
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$fi = Get-Item -LiteralPath $outExe
Write-Host ("Build succeeded: {0} ({1:N0} bytes)" -f $fi.FullName, $fi.Length) -ForegroundColor Green
