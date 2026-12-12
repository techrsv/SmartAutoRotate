<#
.SYNOPSIS
    Read-only diagnostic tool for HP EliteBook x360 / Windows 10/11 automatic screen rotation
    and convertible tablet posture detection.

.DESCRIPTION
    Performs a non-destructive inspection of:
      1. System, BIOS, chassis, and Windows build details
      2. Convertible posture metrics (SM_CONVERTIBLESLATEMODE, SM_SYSTEMDOCKED, PriorityControl)
      3. Display driver rotation support (DEVMODE / EDS_ROTATEDMODE)
      4. WinRT physical & software orientation sensors + live readings
      5. Sensor, Intel ISS, HID Event Filter, GPIO Slate/Dock, Virtual Buttons, HP, and Display PnP devices & driver versions
      6. PnP devices with errors, warnings, or disabled states
      7. Sensor, HID, Display, and HP Windows services & start triggers
      8. Auto-rotation, rotation lock, tablet mode, and sensor privacy registry configuration
      9. Relevant System & Kernel-PnP event log entries
     10. Optional live posture & orientation polling (-LiveTestSeconds)

    Makes NO modifications to the system. Saves a detailed UTF-8 report in:
      Desktop\AutoRotation-Diagnostics\AutoRotation-Diagnostic-Report_<timestamp>.txt

.PARAMETER LiveTestSeconds
    Optional duration (in seconds) to poll posture and sensor orientation live while you
    physically fold the laptop into tablet mode and rotate between Landscape and Portrait.
    Default is 0 (static snapshot only).

.EXAMPLE
    .\diagnose-auto-rotation.ps1
    .\diagnose-auto-rotation.ps1 -LiveTestSeconds 25
#>

[CmdletBinding()]
param(
    [ValidateRange(0, 300)]
    [int]$LiveTestSeconds = 0
)

$ErrorActionPreference = 'Continue'

# --- Output directory on Desktop ---
$desktopPath = [Environment]::GetFolderPath('Desktop')
if ([string]::IsNullOrWhiteSpace($desktopPath)) {
    $desktopPath = Join-Path $env:USERPROFILE 'Desktop'
}
$reportDir = Join-Path $desktopPath 'AutoRotation-Diagnostics'
if (-not (Test-Path -LiteralPath $reportDir)) {
    $null = New-Item -Path $reportDir -ItemType Directory -Force
}
$timestamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$reportPath = Join-Path $reportDir "AutoRotation-Diagnostic-Report_$timestamp.txt"

$sb = [System.Text.StringBuilder]::new()
function Add-Line {
    param([string]$Text = '')
    [void]$sb.AppendLine($Text)
}
function Add-Section {
    param([string]$Title)
    Add-Line ''
    Add-Line ('=' * 80)
    Add-Line "  $Title"
    Add-Line ('=' * 80)
}

# --- Native Win32 helpers (read-only) ---
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Runtime.WindowsRuntime
if (-not ('AutoRotDiag.NativeMethods' -as [type])) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;

namespace AutoRotDiag {
    public static class NativeMethods {
        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        public struct DEVMODE {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;
            public ushort dmSpecVersion;
            public ushort dmDriverVersion;
            public ushort dmSize;
            public ushort dmDriverExtra;
            public uint dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public uint dmDisplayOrientation;
            public uint dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel;
            public uint dmPelsWidth;
            public uint dmPelsHeight;
            public uint dmDisplayFlags;
            public uint dmDisplayFrequency;
            public uint dmICMMethod;
            public uint dmICMIntent;
            public uint dmMediaType;
            public uint dmDitherType;
            public uint dmReserved1;
            public uint dmReserved2;
            public uint dmPanningWidth;
            public uint dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        public static extern bool EnumDisplaySettingsEx(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode, uint dwFlags);
    }
}
"@
}

$asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and
    $_.GetParameters().Count -eq 1 -and
    $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
})[0]

function Invoke-WinRtAwait {
    param($WinRtTask, [Type]$ResultType)
    $asTask = $asTaskGeneric.MakeGenericMethod($ResultType)
    $netTask = $asTask.Invoke($null, @($WinRtTask))
    $netTask.Wait(-1) | Out-Null
    return $netTask.Result
}

$findings = New-Object System.Collections.Generic.List[string]

Add-Line "HP Convertible Auto-Rotation & Tablet Posture Diagnostic Report"
Add-Line "Generated : $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz')"
Add-Line "Computer  : $env:COMPUTERNAME | User: $env:USERNAME"
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
Add-Line "Elevated  : $isAdmin"

# ==============================================================================
# 1. SYSTEM, BIOS & OS DETAILS
# ==============================================================================
Add-Section "1. SYSTEM, BIOS & OS DETAILS"
$os = Get-CimInstance Win32_OperatingSystem
$cs = Get-CimInstance Win32_ComputerSystem
$bios = Get-CimInstance Win32_BIOS
$enc = Get-CimInstance Win32_SystemEnclosure
$ntVer = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -ErrorAction SilentlyContinue

Add-Line "Manufacturer / Model : $($cs.Manufacturer) / $($cs.Model)"
Add-Line "PCSystemType / Ex    : $($cs.PCSystemType) / $($cs.PCSystemTypeEx) (2=Mobile/Laptop, 8=Slate/Tablet)"
Add-Line "ChassisTypes         : $(($enc.ChassisTypes) -join ', ') (31=Convertible, 32=Detachable, 10=Notebook)"
Add-Line "BIOS Version / Date  : $($bios.SMBIOSBIOSVersion) / $($bios.ReleaseDate)"
Add-Line "OS Caption           : $($os.Caption)"
Add-Line "OS Version / Build   : $($os.Version) (Build $($os.BuildNumber).$($ntVer.UBR), DisplayVersion $($ntVer.DisplayVersion))"
Add-Line "Architecture         : $($os.OSArchitecture)"
Add-Line "Sleep States (powercfg /a):"
(powercfg /a 2>&1) | ForEach-Object { Add-Line "  $_" }

# ==============================================================================
# 2. TABLET POSTURE & DISPLAY ROTATION CAPABILITY
# ==============================================================================
Add-Section "2. CONVERTIBLE POSTURE & DISPLAY ROTATION CAPABILITY"
$slateMetric = [AutoRotDiag.NativeMethods]::GetSystemMetrics(0x2003)
$dockMetric  = [AutoRotDiag.NativeMethods]::GetSystemMetrics(0x2004)
$tabletMetric = [AutoRotDiag.NativeMethods]::GetSystemMetrics(86)
$slateReg = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\PriorityControl' -ErrorAction SilentlyContinue).ConvertibleSlateMode
$dockReg  = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\PriorityControl' -ErrorAction SilentlyContinue).SystemDockMode

Add-Line "SM_CONVERTIBLESLATEMODE (0x2003) : $slateMetric (0 = Tablet/Slate mode, 1 = Laptop/Clamshell mode)"
Add-Line "SM_SYSTEMDOCKED (0x2004)         : $dockMetric (0 = Undocked)"
Add-Line "SM_TABLETPC (86)                 : $tabletMetric"
Add-Line "Registry ConvertibleSlateMode    : $slateReg"
Add-Line "Registry SystemDockMode          : $dockReg"

$screens = [System.Windows.Forms.Screen]::AllScreens
Add-Line "Active Screens Count             : $($screens.Count)"
foreach ($scr in $screens) {
    $dm = New-Object AutoRotDiag.NativeMethods+DEVMODE
    $dm.dmSize = [uint16][Runtime.InteropServices.Marshal]::SizeOf($dm)
    $okCur = [AutoRotDiag.NativeMethods]::EnumDisplaySettingsEx($scr.DeviceName, -1, [ref]$dm, 4)
    $rotModes = 0
    $portraitRes = New-Object System.Collections.Generic.HashSet[string]
    $idx = 0
    while ($true) {
        $dmEnum = New-Object AutoRotDiag.NativeMethods+DEVMODE
        $dmEnum.dmSize = [uint16][Runtime.InteropServices.Marshal]::SizeOf($dmEnum)
        if (-not [AutoRotDiag.NativeMethods]::EnumDisplaySettingsEx($scr.DeviceName, $idx, [ref]$dmEnum, 4)) { break }
        if ($dmEnum.dmDisplayOrientation -ne 0) {
            $rotModes++
            if ($dmEnum.dmDisplayOrientation -eq 1 -or $dmEnum.dmDisplayOrientation -eq 3) {
                [void]$portraitRes.Add("$($dmEnum.dmPelsWidth)x$($dmEnum.dmPelsHeight)@$($dmEnum.dmDisplayFrequency)Hz(Orient=$($dmEnum.dmDisplayOrientation))")
            }
        }
        $idx++
    }
    $orientLabel = switch ($dm.dmDisplayOrientation) { 0 {'0 (Landscape)'} 1 {'1 (Portrait 90)'} 2 {'2 (Landscape Flipped)'} 3 {'3 (Portrait 270)'} default {$dm.dmDisplayOrientation} }
    Add-Line "Screen $($scr.DeviceName) (Primary=$($scr.Primary)):"
    Add-Line "  Logical Bounds       : $($scr.Bounds.Width)x$($scr.Bounds.Height)"
    if ($okCur) {
        Add-Line "  Native Mode          : $($dm.dmPelsWidth)x$($dm.dmPelsHeight) @ $($dm.dmDisplayFrequency)Hz | Orientation: $orientLabel"
    }
    Add-Line "  Total Modes (EDS_ROTATEDMODE) : $idx | Rotated Modes: $rotModes"
    if ($rotModes -eq 0) {
        $findings.Add("CRITICAL: Display driver for $($scr.DeviceName) reported 0 rotated display modes.")
    }
}

# ==============================================================================
# 3. WINRT SENSOR DETECTION & READINGS
# ==============================================================================
Add-Section "3. WINRT SENSOR DETECTION & CURRENT READINGS"
$null = [Windows.Devices.Enumeration.DeviceInformation, Windows.Devices.Enumeration, ContentType=WindowsRuntime]
$null = [Windows.Devices.Sensors.Accelerometer, Windows.Devices.Sensors, ContentType=WindowsRuntime]
$null = [Windows.Devices.Sensors.SimpleOrientationSensor, Windows.Devices.Sensors, ContentType=WindowsRuntime]
$null = [Windows.Devices.Sensors.Inclinometer, Windows.Devices.Sensors, ContentType=WindowsRuntime]
$null = [Windows.Devices.Sensors.OrientationSensor, Windows.Devices.Sensors, ContentType=WindowsRuntime]
$null = [Windows.Devices.Sensors.Gyrometer, Windows.Devices.Sensors, ContentType=WindowsRuntime]
$null = [Windows.Devices.Sensors.Compass, Windows.Devices.Sensors, ContentType=WindowsRuntime]
$null = [Windows.Devices.Sensors.LightSensor, Windows.Devices.Sensors, ContentType=WindowsRuntime]
$null = [Windows.Devices.Sensors.HingeAngleSensor, Windows.Devices.Sensors, ContentType=WindowsRuntime]

# Accelerometer (all reading types)
$accelFound = $false
foreach ($rt in @('Standard', 'Linear', 'Gravity')) {
    try {
        $rType = [Windows.Devices.Sensors.AccelerometerReadingType]::$rt
        $sel = [Windows.Devices.Sensors.Accelerometer]::GetDeviceSelector($rType)
        $devs = Invoke-WinRtAwait ([Windows.Devices.Enumeration.DeviceInformation]::FindAllAsync($sel)) ([Windows.Devices.Enumeration.DeviceInformationCollection])
        Add-Line "Accelerometer ($rt): $($devs.Count) device(s)"
        foreach ($d in $devs) {
            $accelFound = $true
            Add-Line "  - Name: $($d.Name) | Enabled: $($d.IsEnabled)"
            Add-Line "    Id  : $($d.Id)"
            try {
                $a = Invoke-WinRtAwait ([Windows.Devices.Sensors.Accelerometer]::FromIdAsync($d.Id)) ([Windows.Devices.Sensors.Accelerometer])
                if ($a) {
                    $r = $a.GetCurrentReading()
                    $mag = [math]::Sqrt([math]::Pow($r.AccelerationX,2) + [math]::Pow($r.AccelerationY,2) + [math]::Pow($r.AccelerationZ,2))
                    Add-Line ("    Reading: X={0:N4}g, Y={1:N4}g, Z={2:N4}g, |g|={3:N4}g (ReportInterval={4}ms)" -f $r.AccelerationX, $r.AccelerationY, $r.AccelerationZ, $mag, $a.ReportInterval)
                } else {
                    Add-Line "    Reading: FromIdAsync returned NULL"
                }
            } catch {
                Add-Line "    Reading Error: $_"
            }
        }
    } catch {
        Add-Line "Accelerometer ($rt) query error: $_"
    }
}
if (-not $accelFound) {
    $findings.Add("CRITICAL: No WinRT Accelerometer detected.")
}

# SimpleOrientationSensor
$sdoCount = 0
try {
    $sel = [Windows.Devices.Sensors.SimpleOrientationSensor]::GetDeviceSelector()
    $devs = Invoke-WinRtAwait ([Windows.Devices.Enumeration.DeviceInformation]::FindAllAsync($sel)) ([Windows.Devices.Enumeration.DeviceInformationCollection])
    $sdoCount = $devs.Count
    Add-Line "SimpleOrientationSensor: $($devs.Count) device(s)"
    foreach ($d in $devs) {
        Add-Line "  - Name: $($d.Name) | Enabled: $($d.IsEnabled)"
        Add-Line "    Id  : $($d.Id)"
        try {
            $s = Invoke-WinRtAwait ([Windows.Devices.Sensors.SimpleOrientationSensor]::FromIdAsync($d.Id)) ([Windows.Devices.Sensors.SimpleOrientationSensor])
            if ($s) {
                Add-Line "    Orientation: $($s.GetCurrentOrientation())"
            } else {
                Add-Line "    Orientation: FromIdAsync returned NULL"
            }
        } catch {
            Add-Line "    Orientation Error: $_"
        }
    }
} catch {
    Add-Line "SimpleOrientationSensor query error: $_"
}
if ($sdoCount -eq 0) {
    $findings.Add("CRITICAL: No WinRT SimpleOrientationSensor detected.")
}

# Enumerate raw {86A19291-...} interface entries (including hardware SDO HID collections)
try {
    $sdoIfAqs = 'System.Devices.InterfaceClassGuid:="{86A19291-0482-402C-BF4C-ADDAC52B1C39}"'
    $sdoIfDevs = Invoke-WinRtAwait ([Windows.Devices.Enumeration.DeviceInformation]::FindAllAsync($sdoIfAqs)) ([Windows.Devices.Enumeration.DeviceInformationCollection])
    Add-Line "Raw {86A19291-0482-402C-BF4C-ADDAC52B1C39} Device Interfaces: $($sdoIfDevs.Count)"
    foreach ($d in $sdoIfDevs) {
        $probe = "NotTested"
        try {
            $sProbe = Invoke-WinRtAwait ([Windows.Devices.Sensors.SimpleOrientationSensor]::FromIdAsync($d.Id)) ([Windows.Devices.Sensors.SimpleOrientationSensor])
            $probe = if ($sProbe) { "Accessible ($($sProbe.GetCurrentOrientation()))" } else { "FromIdAsync returned NULL" }
        } catch {
            $probe = "Error: $_"
        }
        Add-Line "  - Enabled=$($d.IsEnabled) | Probe=$probe | Id=$($d.Id)"
    }
} catch {
    Add-Line "Raw SDO interface query error: $_"
}

# Other default sensors
$otherSensors = @(
    @{ Label='OrientationSensor'; Check={ $o = [Windows.Devices.Sensors.OrientationSensor]::GetDefault(); if ($o) { "FOUND ($($o.DeviceId))" } else { "Not found" } } },
    @{ Label='Inclinometer';      Check={ $i = [Windows.Devices.Sensors.Inclinometer]::GetDefault(); if ($i) { $r = $i.GetCurrentReading(); "FOUND ($($i.DeviceId)) Pitch=$($r.PitchDegrees) Roll=$($r.RollDegrees) Yaw=$($r.YawDegrees)" } else { "Not found" } } },
    @{ Label='Gyrometer';         Check={ $g = [Windows.Devices.Sensors.Gyrometer]::GetDefault(); if ($g) { "FOUND ($($g.DeviceId))" } else { "Not found" } } },
    @{ Label='Compass';           Check={ $c = [Windows.Devices.Sensors.Compass]::GetDefault(); if ($c) { $r = $c.GetCurrentReading(); "FOUND ($($c.DeviceId)) MagNorth=$([math]::Round($r.HeadingMagneticNorth,1))" } else { "Not found" } } },
    @{ Label='LightSensor';       Check={ $l = [Windows.Devices.Sensors.LightSensor]::GetDefault(); if ($l) { "FOUND ($($l.DeviceId))" } else { "Not found" } } },
    @{ Label='HingeAngleSensor';  Check={ $h = Invoke-WinRtAwait ([Windows.Devices.Sensors.HingeAngleSensor]::GetDefaultAsync()) ([Windows.Devices.Sensors.HingeAngleSensor]); if ($h) { $r = Invoke-WinRtAwait ($h.GetCurrentReadingAsync()) ([Windows.Devices.Sensors.HingeAngleReading]); "FOUND ($($h.DeviceId)) Angle=$($r.AngleInDegrees)" } else { "Not found" } } }
)
foreach ($osItem in $otherSensors) {
    try {
        $res = & $osItem.Check
        Add-Line ("{0,-18}: {1}" -f $osItem.Label, $res)
    } catch {
        Add-Line ("{0,-18}: Error - {1}" -f $osItem.Label, $_)
    }
}

# ==============================================================================
# 4. SENSOR, POSTURE, ISS, HP & DISPLAY PNP DEVICES + DRIVER VERSIONS
# ==============================================================================
Add-Section "4. SENSOR, POSTURE, ISS, HP & DISPLAY PNP DEVICES"
$signedDrivers = @{}
Get-CimInstance Win32_PnPSignedDriver -ErrorAction SilentlyContinue | ForEach-Object {
    if ($_.DeviceID) { $signedDrivers[$_.DeviceID.ToUpper()] = $_ }
}
$pnpEntities = @{}
Get-CimInstance Win32_PnPEntity -ErrorAction SilentlyContinue | ForEach-Object {
    if ($_.PNPDeviceID) { $pnpEntities[$_.PNPDeviceID.ToUpper()] = $_ }
}

$allPnp = Get-PnpDevice -ErrorAction SilentlyContinue
$relevantPnp = $allPnp | Where-Object {
    $_.Class -ne 'Biometric' -and (
        $_.Class -in @('Sensor', 'Display', 'Monitor') -or
        $_.InstanceId -match 'VID_8087|9D35|ISH|INT33D|INT344B|9D60|9D61|9D62|HPQ|BUTTONCONVERTER|INTC816|SENSORSWDEVICEENUMERATOR|LENOVO' -or
        $_.FriendlyName -match 'Sensor|Integrated Sensor|HID Event Filter|Laptop or Slate|Dock Mode|Virtual Buttons|Hotkey|Wireless Button|Portable Device Control|Orientation'
    )
} | Sort-Object Class, FriendlyName, InstanceId

foreach ($dev in $relevantPnp) {
    $key = $dev.InstanceId.ToUpper()
    $drv = $signedDrivers[$key]
    $ent = $pnpEntities[$key]
    $drvVer  = if ($drv) { $drv.DriverVersion } else { '' }
    $drvDate = if ($drv) { $drv.DriverDate } else { '' }
    $drvInf  = if ($drv) { $drv.InfName } else { '' }
    $drvProv = if ($drv) { $drv.DriverProviderName } else { '' }
    $svcName = if ($ent) { $ent.Service } else { '' }

    Add-Line ("[{0}] {1}" -f $dev.Status, $dev.FriendlyName)
    Add-Line ("  Class: {0} | Problem: {1} ({2}) | Service: {3}" -f $dev.Class, $dev.Problem, $dev.ConfigManagerErrorCode, $svcName)
    Add-Line ("  Driver: {0} | Date: {1} | INF: {2} | Provider: {3}" -f $drvVer, $drvDate, $drvInf, $drvProv)
    Add-Line ("  InstanceId: {0}" -f $dev.InstanceId)

    if ($dev.Status -ne 'OK' -and $dev.Status -ne 'Unknown') {
        $findings.Add("WARNING: Relevant device '$($dev.FriendlyName)' ($($dev.InstanceId)) has Status='$($dev.Status)', ConfigError='$($dev.ConfigManagerErrorCode)'.")
    }
    if ($dev.Status -eq 'Unknown' -and $dev.Class -ne 'Monitor') {
        $findings.Add("INFO: Non-present/Unknown device '$($dev.FriendlyName)' ($($dev.InstanceId)).")
    }
}

# ==============================================================================
# 5. ALL PNP DEVICES WITH ERRORS / DISABLED / DEGRADED STATUS
# ==============================================================================
Add-Section "5. ALL SYSTEM PNP DEVICES WITH NON-OK STATUS"
$badPnp = $allPnp | Where-Object {
    $_.Status -ne 'OK' -or $_.ConfigManagerErrorCode -ne 0
} | Sort-Object Status, Class, FriendlyName

if (-not $badPnp) {
    Add-Line "No PnP devices with errors or non-OK status found."
} else {
    foreach ($b in $badPnp) {
        $ent = $pnpEntities[$b.InstanceId.ToUpper()]
        $isPresent = if ($ent) { $ent.Present } else { $b.Present }
        Add-Line ("Status={0,-8} | Present={1,-5} | Class={2,-17} | Err={3} | {4} | {5}" -f $b.Status, $isPresent, $b.Class, $b.ConfigManagerErrorCode, $b.FriendlyName, $b.InstanceId)
    }
}

# ==============================================================================
# 6. RELEVANT WINDOWS SERVICES
# ==============================================================================
Add-Section "6. WINDOWS SERVICES (SENSOR, HID, DISPLAY, TABLET, HP, INTEL)"
$svcNames = @(
    'SensorService',
    'SensorDataService',
    'SensrSvc',
    'hidserv',
    'DisplayEnhancementService',
    'DispBrokerDesktopSvc',
    'TextInputManagementService',
    'ShellHWDetection',
    'HP Hotkey Service',
    'HotKeyServiceUWP',
    'hpqcaslwmiex',
    'LanWlanWwanSwitchingServiceUWP',
    'igfxCUIService2.0.0.0',
    'igccservice',
    'esifsvc',
    'WTabletServiceISD',
    'ApHidMonitorService'
)
foreach ($sn in $svcNames) {
    $s = Get-Service -Name $sn -ErrorAction SilentlyContinue
    if ($s) {
        $cimS = Get-CimInstance Win32_Service -Filter "Name='$($sn.Replace("'","''"))'" -ErrorAction SilentlyContinue
        Add-Line ("{0,-32} | Status={1,-8} | StartMode={2,-10} | {3}" -f $s.Name, $s.Status, $cimS.StartMode, $s.DisplayName)
        if ($sn -in @('SensorService', 'SensrSvc', 'hidserv', 'DisplayEnhancementService', 'DispBrokerDesktopSvc')) {
            if ($cimS.StartMode -eq 'Disabled') {
                $findings.Add("CRITICAL: Essential service '$sn' is Disabled.")
            }
            if ($s.Status -ne 'Running' -and $sn -in @('SensorService', 'DispBrokerDesktopSvc')) {
                $findings.Add("WARNING: Service '$sn' is currently $($s.Status) (StartMode=$($cimS.StartMode)).")
            }
        }
    } else {
        Add-Line ("{0,-32} | (Not installed)" -f $sn)
    }
}

# ==============================================================================
# 7. ROTATION, TABLET & SENSOR PRIVACY REGISTRY SETTINGS
# ==============================================================================
Add-Section "7. ROTATION, TABLET MODE & PRIVACY REGISTRY SETTINGS"
$regChecks = @(
    @{ Path='HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AutoRotation'; Desc='Windows AutoRotation State' },
    @{ Path='HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\AutoRotation'; Desc='User AutoRotation Override (if any)' },
    @{ Path='HKLM:\SOFTWARE\Policies\Microsoft\Windows\LocationAndSensors'; Desc='Location & Sensors Policy' },
    @{ Path='HKLM:\SOFTWARE\Policies\Microsoft\Windows\TabletPC'; Desc='TabletPC Policy (HKLM)' },
    @{ Path='HKCU:\SOFTWARE\Policies\Microsoft\Windows\TabletPC'; Desc='TabletPC Policy (HKCU)' },
    @{ Path='HKLM:\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy'; Desc='AppPrivacy Policy' },
    @{ Path='HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Sensor\Overrides\{BFA794E4-F964-4FDB-90F6-51056BFE4B44}'; Desc='Sensor Location Override' },
    @{ Path='HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\sensors'; Desc='Capability Consent: sensors (HKLM)' },
    @{ Path='HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\sensors'; Desc='Capability Consent: sensors (HKCU)' },
    @{ Path='HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\activity'; Desc='Capability Consent: activity (HKLM)' },
    @{ Path='HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\activity'; Desc='Capability Consent: activity (HKCU)' },
    @{ Path='HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\ImmersiveShell'; Desc='ImmersiveShell TabletMode' },
    @{ Path='HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\TabletMode'; Desc='Explorer TabletMode' },
    @{ Path='HKLM:\SYSTEM\CurrentControlSet\Control\PriorityControl'; Desc='PriorityControl (Slate/Dock)' }
)

foreach ($rc in $regChecks) {
    Add-Line "--- $($rc.Desc): $($rc.Path) ---"
    if (Test-Path -LiteralPath $rc.Path) {
        $props = Get-ItemProperty -LiteralPath $rc.Path -ErrorAction SilentlyContinue
        $props.PSObject.Properties | Where-Object { $_.Name -notmatch '^PS(Path|ParentPath|ChildName|Drive|Provider)$' } | ForEach-Object {
            Add-Line ("  {0} = {1}" -f $_.Name, $_.Value)
        }
    } else {
        Add-Line "  (Path does not exist)"
    }
}

$autoRot = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AutoRotation' -ErrorAction SilentlyContinue
if (-not $autoRot) {
    $findings.Add("CRITICAL: HKLM AutoRotation registry key is missing.")
} else {
    if ($autoRot.Enable -ne 1) {
        $findings.Add("WARNING: AutoRotation Enable=$($autoRot.Enable) (Rotation Lock is ON / Auto-rotation disabled).")
    }
    if ($autoRot.SlateEnable -ne 1) {
        $findings.Add("CRITICAL: AutoRotation SlateEnable=$($autoRot.SlateEnable) (Hardware slate rotation disabled).")
    }
    if ($autoRot.SensorPresent -ne 1) {
        $findings.Add("CRITICAL: AutoRotation SensorPresent=$($autoRot.SensorPresent) (Windows has not registered an orientation sensor).")
    }
}

# ==============================================================================
# 8. HP BIOS WMI SETTINGS (IF AVAILABLE)
# ==============================================================================
Add-Section "8. HP BIOS SETTINGS CHECK"
try {
    $biosSettings = Get-CimInstance -Namespace 'root\HP\InstrumentedBIOS' -ClassName 'HP_BIOSSetting' -ErrorAction Stop |
        Where-Object { $_.Name -match 'Sensor|Accel|Tablet|Slate|Rotat|Application Driver|Lid|Touch|Hot|DPTF' }
    foreach ($bs in $biosSettings) {
        Add-Line ("{0,-55} : {1}" -f $bs.Name, $bs.CurrentValue)
    }
} catch {
    Add-Line "HP InstrumentedBIOS WMI namespace unavailable: $_"
}

# ==============================================================================
# 9. RECENT EVENT LOG ENTRIES (SENSOR / WUDFRD / KERNEL-PNP)
# ==============================================================================
Add-Section "9. RELEVANT EVENT LOG ENTRIES"
Add-Line "--- System Log (Event ID 219 / Sensor / Rotation / HID / ISS) ---"
$sysEvents = Get-WinEvent -LogName System -MaxEvents 400 -ErrorAction SilentlyContinue | Where-Object {
    $_.Message -match '8087|9D35|WUDFRd|Sensor|Rotation|INT33D|HidEventFilter|VirtualButtons|ISH'
} | Select-Object -First 20
if ($sysEvents) {
    foreach ($ev in $sysEvents) {
        $msgOneLine = ($ev.Message -replace '\r?\n', ' | ')
        Add-Line ("[{0}] Id={1} ({2}) {3}: {4}" -f $ev.TimeCreated.ToString('yyyy-MM-dd HH:mm:ss'), $ev.Id, $ev.LevelDisplayName, $ev.ProviderName, $msgOneLine)
    }
} else {
    Add-Line "  No matching entries in last 400 System events."
}

Add-Line "--- Kernel-PnP/Configuration (Recent Sensor/HID/ISS errors) ---"
$pnpErrs = Get-WinEvent -LogName 'Microsoft-Windows-Kernel-PnP/Configuration' -MaxEvents 400 -ErrorAction SilentlyContinue | Where-Object {
    $_.LevelDisplayName -match 'Error|Warning' -and $_.Message -match '8087|9D35|INT33D|ISH|HidEventFilter|SensorsHID|SDO'
} | Select-Object -First 15
if ($pnpErrs) {
    foreach ($pe in $pnpErrs) {
        $msgOneLine = ($pe.Message -replace '\r?\n', ' | ')
        Add-Line ("[{0}] Id={1} ({2}): {3}" -f $pe.TimeCreated.ToString('yyyy-MM-dd HH:mm:ss'), $pe.Id, $pe.LevelDisplayName, $msgOneLine)
    }
} else {
    Add-Line "  No matching warning/error entries in last 400 Kernel-PnP/Configuration events."
}

# ==============================================================================
# 10. OPTIONAL LIVE POSTURE & ORIENTATION TEST
# ==============================================================================
if ($LiveTestSeconds -gt 0) {
    Add-Section "10. LIVE POSTURE & ORIENTATION MONITOR ($LiveTestSeconds seconds)"
    Write-Host ""
    Write-Host "Starting $LiveTestSeconds-second live posture & orientation monitor..." -ForegroundColor Cyan
    Write-Host "Please fold the laptop 360 degrees into TABLET mode and rotate it between LANDSCAPE and PORTRAIT, then return to LAPTOP mode." -ForegroundColor Yellow

    $accLive = [Windows.Devices.Sensors.Accelerometer]::GetDefault()
    $sosLive = [Windows.Devices.Sensors.SimpleOrientationSensor]::GetDefault()
    $primaryName = [System.Windows.Forms.Screen]::PrimaryScreen.DeviceName

    for ($t = 1; $t -le $LiveTestSeconds; $t++) {
        $smSlate = [AutoRotDiag.NativeMethods]::GetSystemMetrics(0x2003)
        $regSlate = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\PriorityControl' -ErrorAction SilentlyContinue).ConvertibleSlateMode
        $arProps = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AutoRotation' -ErrorAction SilentlyContinue
        $dmLive = New-Object AutoRotDiag.NativeMethods+DEVMODE
        $dmLive.dmSize = [uint16][Runtime.InteropServices.Marshal]::SizeOf($dmLive)
        [void][AutoRotDiag.NativeMethods]::EnumDisplaySettingsEx($primaryName, -1, [ref]$dmLive, 4)

        $accStr = if ($accLive) {
            $r = $accLive.GetCurrentReading()
            "X={0:N2},Y={1:N2},Z={2:N2}" -f $r.AccelerationX, $r.AccelerationY, $r.AccelerationZ
        } else { 'N/A' }
        $sosStr = if ($sosLive) { $sosLive.GetCurrentOrientation().ToString() } else { 'N/A' }

        $line = ("[{0,2}/{1}s] SlateMetric={2} RegSlate={3} | Accel=({4}) | SDO={5,-30} | DispOrient={6} | AutoRot(En={7},Last={8})" -f `
            $t, $LiveTestSeconds, $smSlate, $regSlate, $accStr, $sosStr, $dmLive.dmDisplayOrientation, $arProps.Enable, $arProps.LastOrientation)
        Write-Host $line
        Add-Line $line
        Start-Sleep -Seconds 1
    }
}

# ==============================================================================
# 11. DIAGNOSTIC SUMMARY
# ==============================================================================
Add-Section "11. DIAGNOSTIC SUMMARY & OBSERVATIONS"
if ($findings.Count -eq 0) {
    Add-Line "All static hardware, driver, service, and registry checks passed (Status=OK)."
    if ($slateMetric -eq 1) {
        Add-Line "NOTE: System is currently in Clamshell/Laptop posture (SM_CONVERTIBLESLATEMODE=1)."
        Add-Line "Windows intentionally suppresses auto-rotation in Clamshell mode. Run with -LiveTestSeconds 30"
        Add-Line "while folding into tablet mode and tilting to confirm whether SM_CONVERTIBLESLATEMODE transitions to 0"
        Add-Line "and whether SimpleOrientationSensor triggers display rotation."
    }
} else {
    foreach ($f in $findings) {
        Add-Line " * $f"
    }
}

# Write UTF-8 report
$sb.ToString() | Out-File -FilePath $reportPath -Encoding utf8 -Force

Write-Host ""
Write-Host "Diagnostic complete. Report saved to:" -ForegroundColor Green
Write-Host "  $reportPath" -ForegroundColor White
if ($findings.Count -gt 0) {
    Write-Host "Findings:" -ForegroundColor Yellow
    $findings | ForEach-Object { Write-Host "  - $_" -ForegroundColor Yellow }
}
