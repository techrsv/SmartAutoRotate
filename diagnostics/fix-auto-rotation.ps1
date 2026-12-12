<#
.SYNOPSIS
    Evidence-based native Windows repair script for HP EliteBook x360 automatic screen rotation
    and convertible tablet posture detection.

.DESCRIPTION
    Must be executed as Administrator. Performs safe, logged, reversible repairs:
      1. Verifies Administrator privileges.
      2. Creates a Windows System Restore Point (where supported).
      3. Exports backups of all rotation, posture, and sensor service registry keys before any edits.
      4. Re-enables any disabled sensor or posture PnP devices (if any are disabled).
      5. Ensures native sensor & display services (SensorService, SensrSvc, SensorDataService,
         hidserv, DisplayEnhancementService, DispBrokerDesktopSvc) are enabled and running.
      6. Verifies/repairs HKLM AutoRotation flags (Enable=1, SlateEnable=1, SensorPresent=1) ONLY if
         missing or misconfigured. Never modifies unrelated registry keys.
      7. Restarts the convertible posture and Intel ISS / HID sensor device nodes via pnputil
         to clear stale WUDFRd (0xC0000365) or posture driver states and force re-detection.
      8. Runs a post-repair posture & sensor verification check and logs all actions.

.PARAMETER VerifySeconds
    Optional seconds to poll live posture and orientation after repair (default 0).

.EXAMPLE
    .\fix-auto-rotation.ps1
    .\fix-auto-rotation.ps1 -VerifySeconds 20
#>

[CmdletBinding()]
param(
    [ValidateRange(0, 300)]
    [int]$VerifySeconds = 0
)

#Requires -RunAsAdministrator
$ErrorActionPreference = 'Stop'

# --- Explicit Administrator check ---
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Error "Administrator privileges are required. Please run PowerShell as Administrator."
    exit 1
}

# --- Setup output & backup folders on Desktop ---
$desktopPath = [Environment]::GetFolderPath('Desktop')
if ([string]::IsNullOrWhiteSpace($desktopPath)) {
    $desktopPath = Join-Path $env:USERPROFILE 'Desktop'
}
$diagRoot   = Join-Path $desktopPath 'AutoRotation-Diagnostics'
$timestamp  = Get-Date -Format 'yyyyMMdd_HHmmss'
$backupDir  = Join-Path $diagRoot "Backup_$timestamp"
$logPath    = Join-Path $diagRoot "Repair-Log_$timestamp.txt"

$null = New-Item -Path $diagRoot -ItemType Directory -Force
$null = New-Item -Path $backupDir -ItemType Directory -Force

function Write-Log {
    param(
        [string]$Message,
        [ValidateSet('INFO', 'ACTION', 'WARN', 'ERROR', 'OK')]
        [string]$Level = 'INFO'
    )
    $stamp = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    $entry = "[$stamp] [$Level] $Message"
    Add-Content -Path $logPath -Value $entry -Encoding utf8
    $color = switch ($Level) {
        'ACTION' { 'Cyan' }
        'OK'     { 'Green' }
        'WARN'   { 'Yellow' }
        'ERROR'  { 'Red' }
        default  { 'Gray' }
    }
    Write-Host $entry -ForegroundColor $color
}

Write-Log "=== Starting HP Convertible Auto-Rotation Repair ==="
Write-Log "Computer: $env:COMPUTERNAME | User: $env:USERNAME | BackupDir: $backupDir"

# --- Native Win32 helper for verification ---
if (-not ('AutoRotFix.NativeMethods' -as [type])) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;

namespace AutoRotFix {
    public static class NativeMethods {
        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);
    }
}
"@
}

$rebootRequired = $false

# ==============================================================================
# STEP 1: CREATE SYSTEM RESTORE POINT (WHERE SUPPORTED)
# ==============================================================================
Write-Log "Step 1: Attempting to create System Restore Point..." 'ACTION'
try {
    $sysDrive = $env:SystemDrive
    $restoreSvc = Get-Service -Name 'VSS' -ErrorAction SilentlyContinue
    if ($restoreSvc) {
        Checkpoint-Computer -Description "Before_AutoRotation_Repair_$timestamp" -RestorePointType "MODIFY_SETTINGS" -ErrorAction Stop
        Write-Log "System Restore Point created successfully." 'OK'
    } else {
        Write-Log "Volume Shadow Copy service unavailable; skipping restore point." 'WARN'
    }
} catch {
    Write-Log "Could not create System Restore Point (may be disabled or within 24h cooldown): $($_.Exception.Message)" 'WARN'
}

# ==============================================================================
# STEP 2: BACK UP RELEVANT REGISTRY KEYS BEFORE ANY MODIFICATION
# ==============================================================================
Write-Log "Step 2: Backing up rotation, posture, and sensor service registry keys..." 'ACTION'
$regBackups = @(
    @{ Key = 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AutoRotation'; File = 'HKLM_AutoRotation.reg' },
    @{ Key = 'HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\AutoRotation'; File = 'HKCU_AutoRotation.reg' },
    @{ Key = 'HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\ImmersiveShell'; File = 'HKCU_ImmersiveShell.reg' },
    @{ Key = 'HKLM\SYSTEM\CurrentControlSet\Control\PriorityControl'; File = 'HKLM_PriorityControl.reg' },
    @{ Key = 'HKLM\SYSTEM\CurrentControlSet\Services\SensorService'; File = 'HKLM_Svc_SensorService.reg' },
    @{ Key = 'HKLM\SYSTEM\CurrentControlSet\Services\SensorDataService'; File = 'HKLM_Svc_SensorDataService.reg' },
    @{ Key = 'HKLM\SYSTEM\CurrentControlSet\Services\SensrSvc'; File = 'HKLM_Svc_SensrSvc.reg' },
    @{ Key = 'HKLM\SYSTEM\CurrentControlSet\Services\hidserv'; File = 'HKLM_Svc_hidserv.reg' },
    @{ Key = 'HKLM\SYSTEM\CurrentControlSet\Services\DisplayEnhancementService'; File = 'HKLM_Svc_DisplayEnhancementService.reg' }
)

foreach ($rb in $regBackups) {
    $psPath = "Registry::$($rb.Key)"
    if (Test-Path -LiteralPath $psPath) {
        $destFile = Join-Path $backupDir $rb.File
        $out = & reg.exe export $rb.Key $destFile /y 2>&1
        if ($LASTEXITCODE -eq 0) {
            Write-Log "Backed up $($rb.Key) -> $($rb.File)" 'OK'
        } else {
            Write-Log "Failed to export $($rb.Key): $out" 'WARN'
        }
    } else {
        Write-Log "Registry key not present (skipping backup): $($rb.Key)" 'INFO'
    }
}

# ==============================================================================
# STEP 3: CHECK & ENABLE ANY DISABLED SENSOR / POSTURE PNP DEVICES
# ==============================================================================
Write-Log "Step 3: Checking for disabled sensor or convertible posture PnP devices..." 'ACTION'
try {
    $targetDevices = Get-PnpDevice -ErrorAction Stop | Where-Object {
        $_.Class -eq 'Sensor' -or
        $_.InstanceId -match 'VID_8087|VEN_8086&DEV_9D35|ISH|ACPI\\INT33D3|ACPI\\INT33D4|ACPI\\INT33D5|ACPI\\INT33D6|BUTTONCONVERTER|HID\\INTC816'
    }

    $disabledDevs = $targetDevices | Where-Object { $_.ConfigManagerErrorCode -eq 22 -or $_.Problem -eq 'CM_PROB_DISABLED' }
    if ($disabledDevs) {
        foreach ($d in $disabledDevs) {
            Write-Log "Enabling disabled device: $($d.FriendlyName) ($($d.InstanceId))" 'ACTION'
            try {
                Enable-PnpDevice -InstanceId $d.InstanceId -Confirm:$false -ErrorAction Stop
                Write-Log "Enabled $($d.InstanceId)" 'OK'
            } catch {
                Write-Log "Failed to enable $($d.InstanceId): $($_.Exception.Message)" 'ERROR'
            }
        }
    } else {
        Write-Log "No disabled sensor or posture PnP devices found (all targeted devices already enabled)." 'OK'
    }
} catch {
    Write-Log "Error inspecting PnP devices: $($_.Exception.Message)" 'ERROR'
}

# ==============================================================================
# STEP 4: VERIFY & REPAIR AUTOROTATION REGISTRY CONFIGURATION (EVIDENCE-ONLY)
# ==============================================================================
Write-Log "Step 4: Verifying HKLM AutoRotation registry configuration..." 'ACTION'
$autoRotPath = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AutoRotation'
try {
    if (-not (Test-Path -LiteralPath $autoRotPath)) {
        $null = New-Item -Path $autoRotPath -Force
        Write-Log "Created missing key: $autoRotPath" 'ACTION'
    }
    $ar = Get-ItemProperty -LiteralPath $autoRotPath

    foreach ($name in @('Enable', 'SlateEnable', 'SensorPresent')) {
        $cur = $ar.$name
        if ($null -eq $cur -or [int]$cur -ne 1) {
            Set-ItemProperty -LiteralPath $autoRotPath -Name $name -Value 1 -Type DWord
            Write-Log "Updated $autoRotPath\$name from '$cur' to 1 (DWORD)." 'ACTION'
        } else {
            Write-Log "Verified $autoRotPath\$name = 1 (no change needed)." 'OK'
        }
    }

    # Check if an unintended per-user AutoRotation lock override exists
    $hkcuAutoRot = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\AutoRotation'
    if (Test-Path -LiteralPath $hkcuAutoRot) {
        $cuAr = Get-ItemProperty -LiteralPath $hkcuAutoRot
        if ($null -ne $cuAr.Enable -and [int]$cuAr.Enable -ne 1) {
            Set-ItemProperty -LiteralPath $hkcuAutoRot -Name 'Enable' -Value 1 -Type DWord
            Write-Log "Updated user override $hkcuAutoRot\Enable from '$($cuAr.Enable)' to 1." 'ACTION'
        }
    }
} catch {
    Write-Log "Error checking/updating AutoRotation registry: $($_.Exception.Message)" 'ERROR'
}

# ==============================================================================
# STEP 5: REPAIR & START SENSOR / HID / DISPLAY SERVICES
# ==============================================================================
Write-Log "Step 5: Checking and repairing sensor & display Windows services..." 'ACTION'
$serviceTargets = @(
    @{ Name = 'SensorService';             TargetStartup = 'Automatic'; EnsureRunning = $true;  Restart = $true },
    @{ Name = 'SensrSvc';                  TargetStartup = 'Automatic'; EnsureRunning = $true;  Restart = $true },
    @{ Name = 'SensorDataService';         TargetStartup = 'Manual';    EnsureRunning = $true;  Restart = $false },
    @{ Name = 'hidserv';                   TargetStartup = 'Automatic'; EnsureRunning = $true;  Restart = $false },
    @{ Name = 'DisplayEnhancementService'; TargetStartup = 'Manual';    EnsureRunning = $true;  Restart = $false },
    @{ Name = 'DispBrokerDesktopSvc';      TargetStartup = 'Automatic'; EnsureRunning = $true;  Restart = $false }
)

foreach ($st in $serviceTargets) {
    $svcName = $st.Name
    try {
        $svc = Get-Service -Name $svcName -ErrorAction SilentlyContinue
        if (-not $svc) {
            Write-Log "Service '$svcName' is not present on this system." 'WARN'
            continue
        }
        $cim = Get-CimInstance Win32_Service -Filter "Name='$svcName'" -ErrorAction Stop
        $curStart = $cim.StartMode # Auto, Manual, Disabled

        $desiredWmiMode = switch ($st.TargetStartup) {
            'Automatic' { 'Auto' }
            default     { $st.TargetStartup }
        }

        if ($curStart -eq 'Disabled' -or ($st.TargetStartup -eq 'Automatic' -and $curStart -ne 'Auto')) {
            Set-Service -Name $svcName -StartupType $st.TargetStartup -ErrorAction Stop
            Write-Log "Changed '$svcName' StartupType from '$curStart' to '$($st.TargetStartup)'." 'ACTION'
        } else {
            Write-Log "Verified '$svcName' StartupType = '$curStart'." 'OK'
        }

        if ($st.Restart -and $svc.Status -eq 'Running') {
            Restart-Service -Name $svcName -Force -ErrorAction Stop
            Write-Log "Restarted service '$svcName' to refresh sensor enumeration." 'ACTION'
        } elseif ($st.EnsureRunning -and $svc.Status -ne 'Running') {
            Start-Service -Name $svcName -ErrorAction Stop
            Write-Log "Started service '$svcName' (was $($svc.Status))." 'ACTION'
        } else {
            Write-Log "Verified '$svcName' is $($svc.Status)." 'OK'
        }
    } catch {
        Write-Log "Service operation warning for '$svcName': $($_.Exception.Message)" 'WARN'
    }
}

# ==============================================================================
# STEP 6: RE-INITIALIZE CONVERTIBLE POSTURE & INTEL ISS SENSOR DEVICE STACK
# ==============================================================================
Write-Log "Step 6: Re-initializing convertible posture and Intel ISS device nodes via pnputil..." 'ACTION'
$restartPatterns = @(
    'PCI\VEN_8086&DEV_9D35*',
    'ACPI\INT33D3*',
    'ACPI\INT33D5*',
    'ACPI\INT33D6*',
    'BUTTONCONVERTER\CONVERTEDDEVICE*',
    'HID\VID_8087*'
)

$allPnp = Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue
foreach ($pat in $restartPatterns) {
    $matches = $allPnp | Where-Object { $_.InstanceId -like $pat }
    foreach ($m in $matches) {
        Write-Log "Restarting device: $($m.FriendlyName) ($($m.InstanceId))" 'ACTION'
        $pnpOut = & pnputil.exe /restart-device "$($m.InstanceId)" 2>&1
        $pnpExit = $LASTEXITCODE
        $pnpText = ($pnpOut -join ' ').Trim()
        if ($pnpExit -eq 0) {
            Write-Log "Device restarted cleanly: $($m.InstanceId)" 'OK'
        } elseif ($pnpExit -eq 3010) {
            $rebootRequired = $true
            Write-Log "Device restart requires reboot (exit 3010): $($m.InstanceId) - $pnpText" 'WARN'
        } else {
            Write-Log "pnputil /restart-device returned code $pnpExit for $($m.InstanceId): $pnpText" 'WARN'
        }
    }
}

# Wait briefly for WUDFHost and SensorService to settle after device restarts
Start-Sleep -Seconds 3

# Ensure SensorService is running after device restart
try {
    $ss = Get-Service -Name 'SensorService' -ErrorAction SilentlyContinue
    if ($ss -and $ss.Status -ne 'Running') {
        Start-Service -Name 'SensorService' -ErrorAction SilentlyContinue
        Write-Log "Re-started SensorService after PnP device re-initialization." 'ACTION'
    }
} catch {
    Write-Log "Could not re-start SensorService: $($_.Exception.Message)" 'WARN'
}

# ==============================================================================
# STEP 7: POST-REPAIR VERIFICATION
# ==============================================================================
Write-Log "Step 7: Running post-repair state verification..." 'ACTION'
$slatePost = [AutoRotFix.NativeMethods]::GetSystemMetrics(0x2003)
$regSlatePost = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\PriorityControl' -ErrorAction SilentlyContinue).ConvertibleSlateMode
$arPost = Get-ItemProperty -LiteralPath $autoRotPath -ErrorAction SilentlyContinue
Write-Log "Post-repair SM_CONVERTIBLESLATEMODE = $slatePost | Reg ConvertibleSlateMode = $regSlatePost" 'INFO'
Write-Log "Post-repair AutoRotation: Enable=$($arPost.Enable), SlateEnable=$($arPost.SlateEnable), SensorPresent=$($arPost.SensorPresent), LastOrientation=$($arPost.LastOrientation)" 'INFO'

$errSensors = Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object {
    ($_.Class -eq 'Sensor' -or $_.InstanceId -match 'VID_8087|DEV_9D35|INT33D|BUTTONCONVERTER') -and
    ($_.Status -ne 'OK' -or $_.ConfigManagerErrorCode -ne 0)
}
if ($errSensors) {
    foreach ($es in $errSensors) {
        Write-Log "Post-repair device warning: $($es.FriendlyName) ($($es.InstanceId)) Status=$($es.Status) Err=$($es.ConfigManagerErrorCode)" 'WARN'
    }
} else {
    Write-Log "All sensor and posture PnP devices report Status=OK after repair." 'OK'
}

if ($VerifySeconds -gt 0) {
    Write-Log "Starting $VerifySeconds-second live verification poll (fold 360 deg into tablet mode and rotate Portrait/Landscape)..." 'ACTION'
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $null = [Windows.Devices.Sensors.SimpleOrientationSensor, Windows.Devices.Sensors, ContentType=WindowsRuntime]
    $sos = [Windows.Devices.Sensors.SimpleOrientationSensor]::GetDefault()
    for ($i = 1; $i -le $VerifySeconds; $i++) {
        $sm = [AutoRotFix.NativeMethods]::GetSystemMetrics(0x2003)
        $rs = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\PriorityControl' -ErrorAction SilentlyContinue).ConvertibleSlateMode
        $sdo = if ($sos) { $sos.GetCurrentOrientation().ToString() } else { 'N/A' }
        $arNow = Get-ItemProperty -LiteralPath $autoRotPath -ErrorAction SilentlyContinue
        Write-Log ("[{0,2}/{1}s] SM_CONVERTIBLESLATEMODE={2} RegSlate={3} | SDO={4,-30} | LastOrient={5}" -f $i, $VerifySeconds, $sm, $rs, $sdo, $arNow.LastOrientation) 'INFO'
        Start-Sleep -Seconds 1
    }
}

Write-Log "=== Repair script completed. Log saved to: $logPath ===" 'OK'
if ($rebootRequired) {
    Write-Log "IMPORTANT: A system reboot is required for PnP device restarts to take full effect." 'WARN'
} else {
    Write-Log "NOTE: If SM_CONVERTIBLESLATEMODE still stays at 1 and the keyboard stays active when folded 360 degrees, perform a full reboot AND an Embedded Controller (EC) Hard Reset (shut down, unplug AC, hold Power button 20 seconds). If still stuck at 1 afterward, the hardware 360-degree Hall/hinge switch is defective." 'INFO'
}
