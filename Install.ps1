<#
.SYNOPSIS
    Installs Smart Auto Rotate for the current user (no Administrator privileges required).

.DESCRIPTION
    - Verifies SmartAutoRotate.exe exists (builds it if missing).
    - Seeds %APPDATA%\SmartAutoRotate\settings.json if not already present.
    - Creates a Start Menu shortcut ("Smart Auto Rotate").
    - Optionally enables Windows Startup (HKCU Run key) if -EnableStartup is specified.
    - Launches SmartAutoRotate.exe (use -Minimized to start in system tray).

.PARAMETER EnableStartup
    Registers Smart Auto Rotate to start automatically at logon for the current user.

.PARAMETER Minimized
    Starts SmartAutoRotate.exe minimized to the system tray.
#>

[CmdletBinding()]
param(
    [switch]$EnableStartup,
    [switch]$Minimized
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$exePath = Join-Path $root 'SmartAutoRotate.exe'
$buildScript = Join-Path $root 'Build.ps1'

if (-not (Test-Path -LiteralPath $exePath)) {
    if (Test-Path -LiteralPath $buildScript) {
        Write-Host "SmartAutoRotate.exe not found; running Build.ps1..." -ForegroundColor Cyan
        & $buildScript
    } else {
        throw "SmartAutoRotate.exe not found at $exePath"
    }
}

# Seed per-user AppData settings if missing
$userConfigDir = Join-Path $env:APPDATA 'SmartAutoRotate'
$userConfigPath = Join-Path $userConfigDir 'settings.json'
$localConfigPath = Join-Path $root 'settings.json'
if (-not (Test-Path -LiteralPath $userConfigDir)) {
    $null = New-Item -Path $userConfigDir -ItemType Directory -Force
}
if (-not (Test-Path -LiteralPath $userConfigPath) -and (Test-Path -LiteralPath $localConfigPath)) {
    Copy-Item -LiteralPath $localConfigPath -Destination $userConfigPath -Force
    Write-Host "Seeded settings: $userConfigPath" -ForegroundColor Green
}

# Create Start Menu shortcut
$startMenuDir = Join-Path ([Environment]::GetFolderPath('Programs')) 'Smart Auto Rotate'
if (-not (Test-Path -LiteralPath $startMenuDir)) {
    $null = New-Item -Path $startMenuDir -ItemType Directory -Force
}
$shortcutPath = Join-Path $startMenuDir 'Smart Auto Rotate.lnk'
$wsh = New-Object -ComObject WScript.Shell
$sc = $wsh.CreateShortcut($shortcutPath)
$sc.TargetPath = $exePath
$sc.WorkingDirectory = $root
$sc.Description = 'Smart Auto Rotate - Sensor-based screen rotation utility'
$sc.Save()
Write-Host "Created Start Menu shortcut: $shortcutPath" -ForegroundColor Green

# Optional startup registration
if ($EnableStartup) {
    $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    if (-not (Test-Path -LiteralPath $runKey)) {
        $null = New-Item -Path $runKey -Force
    }
    Set-ItemProperty -LiteralPath $runKey -Name 'SmartAutoRotate' -Value "`"$exePath`" --minimized" -Type String
    Write-Host "Enabled Windows Startup (Current User): HKCU\...\Run\SmartAutoRotate" -ForegroundColor Green
}

# Launch application
$argList = if ($Minimized) { '--minimized' } else { '' }
if ([string]::IsNullOrEmpty($argList)) {
    Start-Process -FilePath $exePath -WorkingDirectory $root
} else {
    Start-Process -FilePath $exePath -ArgumentList $argList -WorkingDirectory $root
}
Write-Host "Launched SmartAutoRotate.exe." -ForegroundColor Green
