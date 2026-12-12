# Smart Auto Rotate (HP EliteBook x360 1030 G2)

Lightweight native C# (WinRT + Win32) automatic screen rotation utility and PowerShell hardware/driver diagnostic suite for convertible Windows laptops where `SM_CONVERTIBLESLATEMODE` remains stuck at `1` (Laptop/Clamshell).

## Repository Contents

- **`src/` & `SmartAutoRotate.exe`** — Native x64 Windows tray application and live sensor monitor:
  - Event-driven WinRT `Accelerometer` and dual `SimpleOrientationSensor` (lid + base) monitoring
  - Direct Win32 `ChangeDisplaySettingsEx` rotation across all 4 orientations (`0°`, `90°`, `180°`, `270°`)
  - Bypass mode (`AlwaysAutoRotate`), experimental dual-sensor tablet inference, and manual tablet mode toggle
  - Rotation Lock, external monitor protection, sleep/wake recovery, and `Ctrl+Alt+L` emergency restore to Landscape
- **`Build.ps1`** — Compiles `SmartAutoRotate.exe` using the built-in .NET Framework 4.x `csc.exe` and Windows `WinMetadata` (no external NuGet packages required)
- **`Install.ps1` / `Uninstall.ps1`** — Per-user Start Menu shortcut, optional `HKCU\...\Run` startup registration, and clean uninstall
- **`settings.json` / `TEST-REPORT.txt` / `README.txt`** — Default configuration, verification report, and usage guide
- **`diagnostics/`** — Read-only PowerShell diagnostic script (`diagnose-auto-rotation.ps1`), administrator repair script (`fix-auto-rotation.ps1`), HP driver audit (`REQUIRED-HP-DRIVERS.txt`), and root-cause report (`DIAGNOSTIC-REPORT.txt`)

## Quick Start

```powershell
# Build from source (optional, SmartAutoRotate.exe is included)
powershell -ExecutionPolicy Bypass -File .\Build.ps1

# Install & launch (add -EnableStartup -Minimized for logon autostart)
powershell -ExecutionPolicy Bypass -File .\Install.ps1
```
