================================================================================
Smart Auto Rotate - Sensor-Based Screen Rotation Utility
Target Device: HP EliteBook x360 1030 G2 (Windows 10/11 x64)
================================================================================

WHY THIS UTILITY EXISTS
--------------------------------------------------------------------------------
On this laptop, the physical accelerometer and lid/base orientation sensors work
correctly, but SM_CONVERTIBLESLATEMODE remains stuck at 1 (Laptop/Clamshell)
even when folded 360 degrees into tablet mode. Smart Auto Rotate reads the native
Windows WinRT orientation sensors (Accelerometer and dual SimpleOrientationSensor
panels) and rotates the internal display directly via Win32 ChangeDisplaySettingsEx
without modifying BIOS, installing unofficial drivers, or disabling input hardware.

FILES IN THIS DIRECTORY
--------------------------------------------------------------------------------
  SmartAutoRotate.exe   - Compiled 64-bit tray & live sensor monitor application
  src\                  - Complete C# source code
  Build.ps1             - Recompiles SmartAutoRotate.exe via built-in .NET 4.x csc
  Install.ps1           - Creates Start Menu shortcut, seeds settings, optional startup
  Uninstall.ps1         - Stops app, restores Landscape, removes startup & shortcuts
  settings.json         - Configuration file (also synced to %APPDATA%\SmartAutoRotate)
  TEST-REPORT.txt       - Live verification & calibration test results

QUICK START
--------------------------------------------------------------------------------
1. Launch directly:
     Double-click SmartAutoRotate.exe (or run .\Install.ps1)
   - A blue/orange monitor icon appears in the System Tray (notification area).
   - Double-click the tray icon anytime to open the Live Sensor Monitor & Settings.

2. Emergency Restore Landscape Shortcut:
     Press Ctrl + Alt + L at any time to immediately restore Landscape (0 deg)
     and engage Rotation Lock.

3. Optional Windows Startup (after testing):
     Right-click the tray icon -> check "Start with Windows", OR run:
       powershell -ExecutionPolicy Bypass -File .\Install.ps1 -EnableStartup -Minimized

4. Calibration (if 90 deg and 270 deg portrait directions are swapped):
     Open Live Monitor -> check "Swap 90 deg <-> 270 deg (Calibration)"
     (or toggle it in the tray context menu).

5. Posture Modes:
   - Always Auto-Rotate (default): Rotates in all 4 directions based on tilt,
     with a flat-table Z deadzone (|Z| > 0.86g) to prevent desk jitter, and
     automatically returns to Landscape when held upright.
   - Experimental Dual-Sensor Inference: Compares Lid (#0000) and Base (#0001)
     SimpleOrientationSensor panels to infer folded tablet vs laptop posture.
   - Manual Tablet Mode Toggle: Explicit tray/UI toggle for Tablet Mode ON/OFF.

6. Safety Protections:
   - External Monitor Protection: Automatically pauses auto-rotation whenever
     more than one active display is connected.
   - Sleep/Wake Recovery: Automatically detaches sensors on Suspend and rebinds
     after Resume.
   - Single-Instance: Launching a second instance brings up the Monitor window.

7. Uninstall:
     powershell -ExecutionPolicy Bypass -File .\Uninstall.ps1 -RemoveSettings
================================================================================
