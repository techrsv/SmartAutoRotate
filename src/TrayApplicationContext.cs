using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SmartAutoRotate
{
    internal sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        private const int HotkeyId = 0x4C52; // "LR"
        public event EventHandler EmergencyHotkeyPressed;

        public HotkeyWindow()
        {
            CreateParams cp = new CreateParams();
            this.CreateHandle(cp);
            NativeMethods.RegisterHotKey(
                this.Handle,
                HotkeyId,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT,
                (uint)Keys.L);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
            {
                EventHandler handler = EmergencyHotkeyPressed;
                if (handler != null) handler(this, EventArgs.Empty);
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (this.Handle != IntPtr.Zero)
            {
                NativeMethods.UnregisterHotKey(this.Handle, HotkeyId);
                this.DestroyHandle();
            }
        }
    }

    internal sealed class TrayApplicationContext : ApplicationContext
    {
        private readonly SynchronizationContext _uiSync;
        private readonly SensorMonitor _sensorMonitor;
        private readonly PostureEngine _engine;
        private readonly HotkeyWindow _hotkeyWindow;
        private readonly NotifyIcon _trayIcon;
        private readonly System.Windows.Forms.Timer _debounceTimer;

        private AppSettings _settings;
        private MonitorForm _monitorForm;
        private IntPtr _currentIconHandle = IntPtr.Zero;
        private int _lastDrawnStateKey = -1;
        private int _evalQueued = 0;

        // Tray menu items
        private ToolStripMenuItem _miEnabled;
        private ToolStripMenuItem _miLock;
        private ToolStripMenuItem _miManualTablet;
        private ToolStripMenuItem _miModeAlways;
        private ToolStripMenuItem _miModeDual;
        private ToolStripMenuItem _miModeManual;
        private ToolStripMenuItem _miSwap90270;
        private ToolStripMenuItem _miExtMonitor;
        private ToolStripMenuItem _miStartup;

        public TrayApplicationContext(bool startMinimized)
        {
            _uiSync = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            _settings = SettingsManager.Load();
            _engine = new PostureEngine();
            _sensorMonitor = new SensorMonitor();

            _hotkeyWindow = new HotkeyWindow();
            _hotkeyWindow.EmergencyHotkeyPressed += delegate { EmergencyRestoreLandscape(); };

            _debounceTimer = new System.Windows.Forms.Timer();
            _debounceTimer.Interval = 150;
            _debounceTimer.Tick += delegate { EvaluateAndApply(); };

            _trayIcon = new NotifyIcon();
            _trayIcon.ContextMenuStrip = BuildContextMenu();
            _trayIcon.DoubleClick += delegate { ShowMonitorForm(); };
            _trayIcon.Visible = true;

            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

            _sensorMonitor.SensorUpdated += OnSensorUpdated;
            _sensorMonitor.Start();

            SyncMenus();
            EvaluateAndApply();

            if (!startMinimized)
            {
                ShowMonitorForm();
            }
        }

        private ContextMenuStrip BuildContextMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem miOpen = new ToolStripMenuItem("Open Live Monitor && Settings...");
            miOpen.Font = new Font(miOpen.Font, FontStyle.Bold);
            miOpen.Click += delegate { ShowMonitorForm(); };
            menu.Items.Add(miOpen);

            menu.Items.Add(new ToolStripSeparator());

            _miEnabled = new ToolStripMenuItem("Enable Auto-Rotation");
            _miEnabled.Click += delegate
            {
                _settings.Enabled = !_settings.Enabled;
                SettingsManager.Save(_settings);
                OnSettingsUpdated("Auto-Rotation " + (_settings.Enabled ? "Enabled" : "Paused"));
            };
            menu.Items.Add(_miEnabled);

            _miLock = new ToolStripMenuItem("Rotation Lock");
            _miLock.Click += delegate
            {
                _settings.RotationLocked = !_settings.RotationLocked;
                SettingsManager.Save(_settings);
                OnSettingsUpdated("Rotation Lock " + (_settings.RotationLocked ? "ON" : "OFF"));
            };
            menu.Items.Add(_miLock);

            _miManualTablet = new ToolStripMenuItem("Manual Tablet Mode");
            _miManualTablet.Click += delegate
            {
                _settings.Mode = PostureMode.ManualTabletMode;
                _settings.ManualTabletModeActive = !_settings.ManualTabletModeActive;
                SettingsManager.Save(_settings);
                OnSettingsUpdated("Manual Tablet Mode " + (_settings.ManualTabletModeActive ? "ON" : "OFF"));
            };
            menu.Items.Add(_miManualTablet);

            ToolStripMenuItem miPosture = new ToolStripMenuItem("Posture Detection Mode");
            _miModeAlways = new ToolStripMenuItem("Always Auto-Rotate (Bypass Broken Switch)");
            _miModeAlways.Click += delegate { SetPostureMode(PostureMode.AlwaysAutoRotate); };
            _miModeDual = new ToolStripMenuItem("Experimental Dual-Sensor Inference (Lid + Base)");
            _miModeDual.Click += delegate { SetPostureMode(PostureMode.ExperimentalDualSensor); };
            _miModeManual = new ToolStripMenuItem("Manual Tablet Mode Toggle");
            _miModeManual.Click += delegate { SetPostureMode(PostureMode.ManualTabletMode); };
            miPosture.DropDownItems.AddRange(new ToolStripItem[] { _miModeAlways, _miModeDual, _miModeManual });
            menu.Items.Add(miPosture);

            ToolStripMenuItem miRotateNow = new ToolStripMenuItem("Rotate Display Now");
            ToolStripMenuItem miR0 = new ToolStripMenuItem("Landscape (0 deg)");
            miR0.Click += delegate { ManualRotate(NativeMethods.DMDO_DEFAULT, true); };
            ToolStripMenuItem miR90 = new ToolStripMenuItem("Portrait (90 deg)");
            miR90.Click += delegate { ManualRotate(NativeMethods.DMDO_90, true); };
            ToolStripMenuItem miR180 = new ToolStripMenuItem("Landscape Flipped (180 deg)");
            miR180.Click += delegate { ManualRotate(NativeMethods.DMDO_180, true); };
            ToolStripMenuItem miR270 = new ToolStripMenuItem("Portrait Flipped (270 deg)");
            miR270.Click += delegate { ManualRotate(NativeMethods.DMDO_270, true); };
            miRotateNow.DropDownItems.AddRange(new ToolStripItem[] { miR0, miR90, miR180, miR270 });
            menu.Items.Add(miRotateNow);

            ToolStripMenuItem miRestore = new ToolStripMenuItem("Restore Landscape (Ctrl+Alt+L)");
            miRestore.Click += delegate { EmergencyRestoreLandscape(); };
            menu.Items.Add(miRestore);

            menu.Items.Add(new ToolStripSeparator());

            _miSwap90270 = new ToolStripMenuItem("Calibrate: Swap 90 deg <-> 270 deg");
            _miSwap90270.Click += delegate
            {
                _settings.Swap90And270 = !_settings.Swap90And270;
                SettingsManager.Save(_settings);
                OnSettingsUpdated("Swap 90/270 = " + _settings.Swap90And270);
            };
            menu.Items.Add(_miSwap90270);

            _miExtMonitor = new ToolStripMenuItem("Pause on External Monitor");
            _miExtMonitor.Click += delegate
            {
                _settings.ExternalMonitorProtection = !_settings.ExternalMonitorProtection;
                SettingsManager.Save(_settings);
                OnSettingsUpdated("External Monitor Protection = " + _settings.ExternalMonitorProtection);
            };
            menu.Items.Add(_miExtMonitor);

            _miStartup = new ToolStripMenuItem("Start with Windows");
            _miStartup.Click += delegate { ToggleStartup(!SettingsManager.IsStartupEnabled()); };
            menu.Items.Add(_miStartup);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miExit = new ToolStripMenuItem("Exit");
            miExit.Click += delegate { ExitApplication(); };
            menu.Items.Add(miExit);

            return menu;
        }

        private void SetPostureMode(PostureMode mode)
        {
            _settings.Mode = mode;
            SettingsManager.Save(_settings);
            OnSettingsUpdated("Posture Mode: " + mode);
        }

        public AppSettings GetSettingsSnapshot()
        {
            AppSettings copy = new AppSettings();
            copy.Enabled = _settings.Enabled;
            copy.RotationLocked = _settings.RotationLocked;
            copy.PostureModeInt = _settings.PostureModeInt;
            copy.ManualTabletModeActive = _settings.ManualTabletModeActive;
            copy.Swap90And270 = _settings.Swap90And270;
            copy.Invert180 = _settings.Invert180;
            copy.SensitivityThresholdG = _settings.SensitivityThresholdG;
            copy.FlatZDeadzoneG = _settings.FlatZDeadzoneG;
            copy.DebounceDelayMs = _settings.DebounceDelayMs;
            copy.ExternalMonitorProtection = _settings.ExternalMonitorProtection;
            copy.RestoreLandscapeOnLaptopOrExit = _settings.RestoreLandscapeOnLaptopOrExit;
            copy.UseAccelerometerEngine = _settings.UseAccelerometerEngine;
            return copy;
        }

        public void ApplyNewSettings(AppSettings updated)
        {
            _settings = updated;
            SettingsManager.Save(_settings);
            OnSettingsUpdated("Settings updated");
        }

        public void ToggleStartup(bool enable)
        {
            bool ok = SettingsManager.SetStartupEnabled(enable, Application.ExecutablePath);
            _engine.SetLastAction(ok
                ? ("Windows startup " + (enable ? "enabled" : "disabled"))
                : "Failed to update Windows startup key");
            SyncMenus();
            if (_monitorForm != null && !_monitorForm.IsDisposed)
            {
                _monitorForm.SyncSettingsToUi(_settings);
            }
        }

        public void ReinitializeSensors()
        {
            _engine.SetLastAction("Re-initializing sensors...");
            _sensorMonitor.Reinitialize();
            EvaluateAndApply();
        }

        public void ManualRotate(int targetOrientation, bool lockRotation)
        {
            if (lockRotation)
            {
                _settings.RotationLocked = true;
                SettingsManager.Save(_settings);
            }
            string err;
            if (DisplayManager.SetOrientation(targetOrientation, out err))
            {
                _engine.SetLastAction("Manual rotate -> " + DisplayManager.FormatOrientationName(targetOrientation) + (lockRotation ? " (Locked)" : ""));
            }
            else
            {
                _engine.SetLastAction("Rotate failed: " + err);
            }
            SyncMenus();
            if (_monitorForm != null && !_monitorForm.IsDisposed)
            {
                _monitorForm.SyncSettingsToUi(_settings);
            }
            EvaluateAndApply();
        }

        public void EmergencyRestoreLandscape()
        {
            _settings.RotationLocked = true;
            SettingsManager.Save(_settings);
            string err;
            if (DisplayManager.SetOrientation(NativeMethods.DMDO_DEFAULT, out err))
            {
                _engine.SetLastAction("Emergency Restore Landscape (Ctrl+Alt+L) + Rotation Lock ON");
                _trayIcon.ShowBalloonTip(1800, "Smart Auto Rotate", "Restored Landscape (0 deg) and enabled Rotation Lock.", ToolTipIcon.Info);
            }
            else
            {
                _engine.SetLastAction("Emergency restore failed: " + err);
            }
            SyncMenus();
            if (_monitorForm != null && !_monitorForm.IsDisposed)
            {
                _monitorForm.SyncSettingsToUi(_settings);
            }
            EvaluateAndApply();
        }

        public void RequestShowMonitorFromThread()
        {
            _uiSync.Post(delegate { ShowMonitorForm(); }, null);
        }

        public void ShowMonitorForm()
        {
            if (_monitorForm == null || _monitorForm.IsDisposed)
            {
                _monitorForm = new MonitorForm(this);
            }
            _monitorForm.SyncSettingsToUi(_settings);
            if (!_monitorForm.Visible)
            {
                _monitorForm.Show();
            }
            _monitorForm.WindowState = FormWindowState.Normal;
            _monitorForm.Activate();
            EvaluateAndApply();
        }

        private void OnSettingsUpdated(string reason)
        {
            _engine.SetLastAction(reason);
            _engine.ResetDebounce();
            SyncMenus();
            if (_monitorForm != null && !_monitorForm.IsDisposed)
            {
                _monitorForm.SyncSettingsToUi(_settings);
            }
            EvaluateAndApply();
        }

        private void SyncMenus()
        {
            _miEnabled.Checked = _settings.Enabled;
            _miLock.Checked = _settings.RotationLocked;
            _miManualTablet.Checked = _settings.Mode == PostureMode.ManualTabletMode && _settings.ManualTabletModeActive;
            _miModeAlways.Checked = _settings.Mode == PostureMode.AlwaysAutoRotate;
            _miModeDual.Checked = _settings.Mode == PostureMode.ExperimentalDualSensor;
            _miModeManual.Checked = _settings.Mode == PostureMode.ManualTabletMode;
            _miSwap90270.Checked = _settings.Swap90And270;
            _miExtMonitor.Checked = _settings.ExternalMonitorProtection;
            _miStartup.Checked = SettingsManager.IsStartupEnabled();
        }

        private void OnSensorUpdated(object sender, SensorSnapshot snap)
        {
            if (Interlocked.Exchange(ref _evalQueued, 1) == 0)
            {
                _uiSync.Post(delegate
                {
                    Interlocked.Exchange(ref _evalQueued, 0);
                    EvaluateAndApply();
                }, null);
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend)
            {
                _debounceTimer.Stop();
                _engine.SetLastAction("System suspending...");
                _sensorMonitor.Suspend();
            }
            else if (e.Mode == PowerModes.Resume)
            {
                _engine.SetLastAction("System resumed; recovering sensors...");
                _sensorMonitor.ResumeAfterWake();
            }
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            _uiSync.Post(delegate { EvaluateAndApply(); }, null);
        }

        private void EvaluateAndApply()
        {
            SensorSnapshot snap = _sensorMonitor.GetSnapshot();
            DisplayStatusInfo disp = DisplayManager.GetStatus();

            int? targetToApply;
            EngineState state = _engine.Evaluate(_settings, snap, disp, out targetToApply);

            if (targetToApply.HasValue)
            {
                string err;
                if (DisplayManager.SetOrientation(targetToApply.Value, out err))
                {
                    _engine.SetLastAction("Auto-rotated -> " + DisplayManager.FormatOrientationName(targetToApply.Value));
                    disp = DisplayManager.GetStatus();
                }
                else
                {
                    _engine.SetLastAction("Auto-rotate error: " + err);
                }
                state.LastAction = _engine.GetType() != null ? state.LastAction : "";
                // Refresh state snapshot after rotation
                int? dummy;
                state = _engine.Evaluate(_settings, snap, disp, out dummy);
            }

            // Run debounce timer ONLY while waiting for a pending orientation change
            if (state.HasCandidate && state.CandidateOrientation != disp.CurrentOrientation && state.RotationAllowed)
            {
                if (!_debounceTimer.Enabled) _debounceTimer.Start();
            }
            else
            {
                if (_debounceTimer.Enabled) _debounceTimer.Stop();
            }

            UpdateTrayVisuals(disp, state);

            if (_monitorForm != null && !_monitorForm.IsDisposed && _monitorForm.Visible)
            {
                _monitorForm.UpdateTelemetry(snap, disp, state);
            }
        }

        private void UpdateTrayVisuals(DisplayStatusInfo disp, EngineState state)
        {
            string tip = string.Format("Smart Auto Rotate: {0} | {1}",
                DisplayManager.FormatOrientationName(disp.CurrentOrientation),
                state.PostureLabel);
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            _trayIcon.Text = tip;

            int stateKey = (disp.CurrentOrientation & 3)
                | ((_settings.RotationLocked ? 1 : 0) << 2)
                | ((_settings.Enabled ? 1 : 0) << 3)
                | ((state.IsPausedExternalMonitor ? 1 : 0) << 4);

            if (stateKey != _lastDrawnStateKey)
            {
                _lastDrawnStateKey = stateKey;
                UpdateDynamicIcon(disp.CurrentOrientation, _settings.RotationLocked || !_settings.Enabled || state.IsPausedExternalMonitor);
            }
        }

        private void UpdateDynamicIcon(int orientation, bool pausedOrLocked)
        {
            using (Bitmap bmp = new Bitmap(16, 16))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                Color fill = pausedOrLocked ? Color.FromArgb(200, 120, 40) : Color.FromArgb(0, 120, 215);
                Color border = Color.White;

                Rectangle rect = (orientation % 2 == 1)
                    ? new Rectangle(3, 1, 10, 14)   // Portrait
                    : new Rectangle(1, 3, 14, 10);  // Landscape

                using (SolidBrush br = new SolidBrush(fill))
                using (Pen pen = new Pen(border, 1.2f))
                {
                    g.FillRectangle(br, rect);
                    g.DrawRectangle(pen, rect);
                }

                if (pausedOrLocked)
                {
                    using (SolidBrush lockBr = new SolidBrush(Color.Gold))
                    {
                        g.FillEllipse(lockBr, 10, 10, 5, 5);
                    }
                }

                IntPtr newHandle = bmp.GetHicon();
                Icon newIcon = Icon.FromHandle(newHandle);
                _trayIcon.Icon = newIcon;

                if (_currentIconHandle != IntPtr.Zero)
                {
                    NativeMethods.DestroyIcon(_currentIconHandle);
                }
                _currentIconHandle = newHandle;
            }
        }

        private void ExitApplication()
        {
            _debounceTimer.Stop();
            if (_settings.RestoreLandscapeOnLaptopOrExit)
            {
                DisplayStatusInfo disp = DisplayManager.GetStatus();
                if (disp.CurrentOrientation != NativeMethods.DMDO_DEFAULT && !disp.ExternalMonitorActive)
                {
                    string err;
                    DisplayManager.SetOrientation(NativeMethods.DMDO_DEFAULT, out err);
                }
            }

            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _sensorMonitor.Dispose();
            _hotkeyWindow.Dispose();

            if (_monitorForm != null && !_monitorForm.IsDisposed)
            {
                _monitorForm.AllowClose = true;
                _monitorForm.Close();
            }

            _trayIcon.Visible = false;
            _trayIcon.Dispose();

            if (_currentIconHandle != IntPtr.Zero)
            {
                NativeMethods.DestroyIcon(_currentIconHandle);
                _currentIconHandle = IntPtr.Zero;
            }

            ExitThread();
        }
    }
}
