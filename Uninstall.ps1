<#
.SYNOPSIS
    Cleanly uninstalls Smart Auto Rotate settings, startup entry, and shortcuts, and restores Landscape orientation.

.PARAMETER RemoveSettings
    Also deletes %APPDATA%\SmartAutoRotate\settings.json.

.PARAMETER RemoveAppFolder
    Also removes the SmartAutoRotate application folder after stopping the process.
#>

[CmdletBinding()]
param(
    [switch]$RemoveSettings,
    [switch]$RemoveAppFolder
)

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

# 1. Stop running SmartAutoRotate process
$procs = Get-Process -Name 'SmartAutoRotate' -ErrorAction SilentlyContinue
if ($procs) {
    Write-Host "Stopping running SmartAutoRotate process..." -ForegroundColor Cyan
    $procs | Stop-Process -Force
    Start-Sleep -Milliseconds 600
}

# 2. Restore primary screen to Landscape (0 deg) if currently rotated
try {
    Add-Type -AssemblyName System.Windows.Forms
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class UninstDisp {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct DEVMODE {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public uint dmFields; public int dmPositionX, dmPositionY;
        public uint dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }
    [DllImport("user32.dll", CharSet = CharSet.Ansi)]
    public static extern bool EnumDisplaySettingsEx(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode, uint dwFlags);
    [DllImport("user32.dll", CharSet = CharSet.Ansi)]
    public static extern int ChangeDisplaySettingsEx(string lpszDeviceName, ref DEVMODE lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);
}
"@ -ErrorAction SilentlyContinue
    $devName = [System.Windows.Forms.Screen]::PrimaryScreen.DeviceName
    $dm = New-Object UninstDisp+DEVMODE
    $dm.dmSize = [uint16][Runtime.InteropServices.Marshal]::SizeOf($dm)
    if ([UninstDisp]::EnumDisplaySettingsEx($devName, -1, [ref]$dm, 4)) {
        if ($dm.dmDisplayOrientation -ne 0) {
            if (($dm.dmDisplayOrientation % 2) -eq 1) {
                $tmp = $dm.dmPelsWidth; $dm.dmPelsWidth = $dm.dmPelsHeight; $dm.dmPelsHeight = $tmp
            }
            $dm.dmDisplayOrientation = 0
            $dm.dmFields = 0x00000080 -bor 0x00080000 -bor 0x00100000
            $null = [UninstDisp]::ChangeDisplaySettingsEx($devName, [ref]$dm, [IntPtr]::Zero, 1, [IntPtr]::Zero)
            Write-Host "Restored display $devName to Landscape (0 deg)." -ForegroundColor Green
        }
    }
} catch {
    Write-Host "Display restore warning: $_" -ForegroundColor Yellow
}

# 3. Remove HKCU Windows Startup entry
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (Test-Path -LiteralPath $runKey) {
    $val = Get-ItemProperty -LiteralPath $runKey -Name 'SmartAutoRotate' -ErrorAction SilentlyContinue
    if ($val) {
        Remove-ItemProperty -LiteralPath $runKey -Name 'SmartAutoRotate' -Force
        Write-Host "Removed startup registry entry: HKCU\...\Run\SmartAutoRotate" -ForegroundColor Green
    }
}

# 4. Remove Start Menu shortcut folder
$startMenuDir = Join-Path ([Environment]::GetFolderPath('Programs')) 'Smart Auto Rotate'
if (Test-Path -LiteralPath $startMenuDir) {
    Remove-Item -LiteralPath $startMenuDir -Recurse -Force
    Write-Host "Removed Start Menu shortcut folder: $startMenuDir" -ForegroundColor Green
}

# 5. Optional: remove %APPDATA%\SmartAutoRotate
if ($RemoveSettings) {
    $userConfigDir = Join-Path $env:APPDATA 'SmartAutoRotate'
    if (Test-Path -LiteralPath $userConfigDir) {
        Remove-Item -LiteralPath $userConfigDir -Recurse -Force
        Write-Host "Removed user settings folder: $userConfigDir" -ForegroundColor Green
    }
}

Write-Host "Smart Auto Rotate uninstall completed." -ForegroundColor Green

if ($RemoveAppFolder) {
    Write-Host "Scheduling removal of $root..." -ForegroundColor Yellow
    Start-Process -FilePath 'cmd.exe' -ArgumentList "/c timeout /t 2 >nul & rmdir /s /q `"$root`"" -WindowStyle Hidden
}
