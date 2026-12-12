================================================================================
HP EliteBook x360 1030 G2 - Automatic Screen Rotation Diagnostic & Repair Guide
================================================================================

FILES INCLUDED IN THIS FOLDER (c:\Users\user\Desktop\Script):
  1. diagnose-auto-rotation.ps1  - Read-only hardware, driver, service, and
                                   registry diagnostic script.
  2. fix-auto-rotation.ps1       - Administrator-only repair script (creates
                                   restore point, backs up registry, repairs
                                   sensor services/AutoRotation flags, and
                                   re-initializes posture/ISS devices).
  3. DIAGNOSTIC-REPORT.txt       - Root-cause analysis report from diagnosis.
  4. REQUIRED-HP-DRIVERS.txt     - Audit of installed vs required HP/Intel
                                   drivers for EliteBook x360 1030 G2.
  5. README.txt                  - This instruction file.

All reports, registry backups, and repair logs are saved automatically to:
  %USERPROFILE%\Desktop\AutoRotation-Diagnostics\

--------------------------------------------------------------------------------
STEP 1: RUN READ-ONLY DIAGNOSTIC (NO SYSTEM CHANGES)
--------------------------------------------------------------------------------
Open PowerShell (standard or Administrator) and run:

  cd C:\Users\user\Desktop\Script
  powershell -NoProfile -ExecutionPolicy Bypass -File .\diagnose-auto-rotation.ps1

Optional live fold/rotation test (25-second live monitor):
  powershell -NoProfile -ExecutionPolicy Bypass -File .\diagnose-auto-rotation.ps1 -LiveTestSeconds 25

During the 25-second test, fold the display 360 degrees behind the keyboard
into Tablet position, tilt Portrait and Landscape, and return to Laptop mode.

--------------------------------------------------------------------------------
STEP 2: RUN REPAIR SCRIPT (REQUIRES ADMINISTRATOR)
--------------------------------------------------------------------------------
1. Right-click Start -> select "Terminal (Admin)" or "PowerShell (Admin)".
2. Run:

   cd C:\Users\user\Desktop\Script
   powershell -NoProfile -ExecutionPolicy Bypass -File .\fix-auto-rotation.ps1 -VerifySeconds 20

What fix-auto-rotation.ps1 does:
  - Verifies Administrator elevation.
  - Attempts to create a Windows System Restore Point.
  - Exports .reg backups of AutoRotation, PriorityControl, ImmersiveShell, and
    sensor service keys to Desktop\AutoRotation-Diagnostics\Backup_<timestamp>\.
  - Enables any disabled sensor or posture PnP devices (if found).
  - Verifies HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AutoRotation
    (Enable=1, SlateEnable=1, SensorPresent=1).
  - Sets SensorService and SensrSvc to Automatic, starts SensorDataService,
    and ensures hidserv, DisplayEnhancementService, and DispBrokerDesktopSvc
    are running.
  - Restarts ACPI\INT33D3, ACPI\INT33D5, ACPI\INT33D6, BUTTONCONVERTER,
    PCI\VEN_8086&DEV_9D35 (Intel ISS), and HID\VID_8087 sensor nodes via
    pnputil /restart-device.
  - Logs every action to Desktop\AutoRotation-Diagnostics\Repair-Log_<timestamp>.txt.

--------------------------------------------------------------------------------
STEP 3: REBOOT & EMBEDDED CONTROLLER (EC) HARD RESET (IF NEEDED)
--------------------------------------------------------------------------------
Why a reboot may be required:
  - Kernel PnP device restarts (HidEventFilter, msgpiowin32, VirtualButtons,
    and Intel ISS) or UMDF WUDFRd sensor host reloads may return exit code 3010
    (Reboot Required) so Windows rebinds the hinge/slate indicator stack cleanly.

If after running fix-auto-rotation.ps1 and rebooting, SM_CONVERTIBLESLATEMODE
still remains 1 and the built-in keyboard/touchpad STILL stay active when folded
360 degrees:
  1. Shut down Windows completely (Start -> Power -> Shut down; do not Restart).
  2. Unplug the AC charger and all USB devices.
  3. Press and hold the Power button for 20-25 seconds to reset the Embedded
     Controller (EC).
  4. Reconnect AC power and boot normally.
  5. Re-run:
     powershell -NoProfile -ExecutionPolicy Bypass -File .\diagnose-auto-rotation.ps1 -LiveTestSeconds 25

IMPORTANT HARDWARE NOTE:
If SM_CONVERTIBLESLATEMODE still stays at 1 and the keyboard/touchpad never
disable when folded 360 degrees even after fix-auto-rotation.ps1, reboot, and
the EC Hard Reset, then the hardware 360-degree Hall-effect magnetic sensor /
bezel magnet / hinge switch is physically defective or disconnected. Do NOT
install third-party rotation hacks if hardware posture switching is broken.

--------------------------------------------------------------------------------
STEP 4: PHASE 4 TESTING & VERIFICATION CHECKLIST
--------------------------------------------------------------------------------
After running fix-auto-rotation.ps1 (and rebooting if prompted), verify all 7:
  [ ] 1. Laptop mode       : Screen is Landscape (DispOrient=0), keyboard &
                           touchpad active, SM_CONVERTIBLESLATEMODE=1.
  [ ] 2. Tablet mode (360) : Fold screen 360 deg behind base; verify
                           SM_CONVERTIBLESLATEMODE=0 and keyboard/touchpad turn off.
  [ ] 3. Portrait mode     : Hold folded tablet vertically; display rotates
                           to Portrait (90 or 270 deg).
  [ ] 4. Landscape mode    : Hold folded tablet horizontally; display returns
                           to Landscape (0 or 180 deg).
  [ ] 5. Inside apps       : Test rotation on Desktop and inside open apps
                           (e.g., Edge, File Explorer, Settings).
  [ ] 6. Rotation Lock     : Open Settings -> System -> Display -> toggle
                           "Rotation lock" On (blocks rotation) then Off
                           (resumes auto-rotation).
  [ ] 7. Return to Laptop  : Fold screen back to normal laptop angle; display
                           automatically restores Landscape and re-enables
                           keyboard & touchpad (SM_CONVERTIBLESLATEMODE=1).

--------------------------------------------------------------------------------
ROLLBACK (IF NEEDED)
--------------------------------------------------------------------------------
To restore original registry values, double-click or import the .reg files in:
  %USERPROFILE%\Desktop\AutoRotation-Diagnostics\Backup_<timestamp>\
or use Windows System Restore to revert to "Before_AutoRotation_Repair_<timestamp>".
================================================================================
