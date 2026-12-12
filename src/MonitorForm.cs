using System;
using System.Drawing;
using System.Windows.Forms;

namespace SmartAutoRotate
{
    internal sealed class MonitorForm : Form
    {
        private readonly TrayApplicationContext _controller;
        private bool _loadingUi;

        // Live labels
        private Label _lblSensorStatus;
        private Label _lblAccel;
        private Label _lblLidSdo;
        private Label _lblBaseSdo;
        private Label _lblPosture;
        private Label _lblDisplay;
        private Label _lblLastAction;

        // Settings controls
        private CheckBox _chkEnabled;
        private CheckBox _chkRotationLock;
        private ComboBox _cmbPostureMode;
        private CheckBox _chkManualTablet;
        private CheckBox _chkUseAccel;
        private CheckBox _chkSwap90270;
        private CheckBox _chkInvert180;
        private CheckBox _chkExtMonitorProt;
        private CheckBox _chkRestoreLandscape;
        private CheckBox _chkStartup;

        private NumericUpDown _numSensitivity;
        private NumericUpDown _numFlatZ;
        private NumericUpDown _numDelayMs;

        public bool AllowClose { get; set; }

        public MonitorForm(TrayApplicationContext controller)
        {
            _controller = controller;
            InitializeUi();
        }

        private void InitializeUi()
        {
            this.Text = "Smart Auto Rotate - Live Sensor Monitor & Settings";
            this.Size = new Size(560, 620);
            this.MinimumSize = new Size(540, 600);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.Font = new Font("Segoe UI", 9F);

            int y = 12;

            // --- Group 1: Live Sensor & Display Telemetry ---
            GroupBox grpLive = new GroupBox();
            grpLive.Text = "Live Sensor, Posture & Display Telemetry";
            grpLive.Location = new Point(12, y);
            grpLive.Size = new Size(520, 195);
            this.Controls.Add(grpLive);

            int ly = 22;
            _lblSensorStatus = AddTelemetryRow(grpLive, "Sensor Engine:", ly); ly += 23;
            _lblAccel        = AddTelemetryRow(grpLive, "Accelerometer:", ly); ly += 23;
            _lblLidSdo       = AddTelemetryRow(grpLive, "Lid Sensor:", ly); ly += 23;
            _lblBaseSdo      = AddTelemetryRow(grpLive, "Base Sensor:", ly); ly += 23;
            _lblPosture      = AddTelemetryRow(grpLive, "Posture State:", ly); ly += 23;
            _lblDisplay      = AddTelemetryRow(grpLive, "Display State:", ly); ly += 23;
            _lblLastAction   = AddTelemetryRow(grpLive, "Last Event:", ly);

            y += 205;

            // --- Group 2: Controls & Calibration ---
            GroupBox grpCtrl = new GroupBox();
            grpCtrl.Text = "Rotation Controls, Sensitivity & Calibration";
            grpCtrl.Location = new Point(12, y);
            grpCtrl.Size = new Size(520, 275);
            this.Controls.Add(grpCtrl);

            _chkEnabled = new CheckBox { Text = "Enable Smart Auto Rotate", Location = new Point(14, 24), AutoSize = true };
            _chkRotationLock = new CheckBox { Text = "Rotation Lock", Location = new Point(260, 24), AutoSize = true };

            Label lblPm = new Label { Text = "Posture Mode:", Location = new Point(14, 54), AutoSize = true };
            _cmbPostureMode = new ComboBox
            {
                Location = new Point(130, 51),
                Width = 370,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cmbPostureMode.Items.Add("Always Auto-Rotate (Bypass SM_CONVERTIBLESLATEMODE=1)");
            _cmbPostureMode.Items.Add("Experimental Dual-Sensor Inference (Lid + Base)");
            _cmbPostureMode.Items.Add("Manual Tablet Mode Toggle");

            _chkManualTablet = new CheckBox { Text = "Manual Tablet Mode Active", Location = new Point(14, 84), AutoSize = true };
            _chkUseAccel = new CheckBox { Text = "Use Accelerometer Sensitivity Engine", Location = new Point(260, 84), AutoSize = true };

            _chkSwap90270 = new CheckBox { Text = "Swap 90 deg <-> 270 deg (Calibration)", Location = new Point(14, 112), AutoSize = true };
            _chkInvert180 = new CheckBox { Text = "Invert 0 deg <-> 180 deg", Location = new Point(260, 112), AutoSize = true };

            _chkExtMonitorProt = new CheckBox { Text = "Pause on External Monitor", Location = new Point(14, 140), AutoSize = true };
            _chkRestoreLandscape = new CheckBox { Text = "Restore Landscape on Laptop/Exit", Location = new Point(260, 140), AutoSize = true };

            _chkStartup = new CheckBox { Text = "Start Automatically with Windows (Current User)", Location = new Point(14, 168), AutoSize = true };

            Label lblSens = new Label { Text = "Tilt Threshold (g):", Location = new Point(14, 202), AutoSize = true };
            _numSensitivity = new NumericUpDown
            {
                Location = new Point(130, 200),
                Width = 75,
                DecimalPlaces = 2,
                Increment = 0.05M,
                Minimum = 0.35M,
                Maximum = 0.90M
            };

            Label lblFlat = new Label { Text = "Flat Z Deadzone (g):", Location = new Point(240, 202), AutoSize = true };
            _numFlatZ = new NumericUpDown
            {
                Location = new Point(370, 200),
                Width = 75,
                DecimalPlaces = 2,
                Increment = 0.02M,
                Minimum = 0.65M,
                Maximum = 0.98M
            };

            Label lblDelay = new Label { Text = "Rotation Delay (ms):", Location = new Point(14, 234), AutoSize = true };
            _numDelayMs = new NumericUpDown
            {
                Location = new Point(130, 232),
                Width = 75,
                Increment = 50,
                Minimum = 100,
                Maximum = 5000
            };

            Label lblShortcut = new Label
            {
                Text = "Emergency Shortcut: Ctrl + Alt + L (Restore Landscape)",
                Location = new Point(240, 234),
                AutoSize = true,
                ForeColor = Color.DimGray
            };

            grpCtrl.Controls.AddRange(new Control[]
            {
                _chkEnabled, _chkRotationLock,
                lblPm, _cmbPostureMode,
                _chkManualTablet, _chkUseAccel,
                _chkSwap90270, _chkInvert180,
                _chkExtMonitorProt, _chkRestoreLandscape,
                _chkStartup,
                lblSens, _numSensitivity,
                lblFlat, _numFlatZ,
                lblDelay, _numDelayMs,
                lblShortcut
            });

            // Wire change events
            _chkEnabled.CheckedChanged += OnUiSettingChanged;
            _chkRotationLock.CheckedChanged += OnUiSettingChanged;
            _cmbPostureMode.SelectedIndexChanged += OnUiSettingChanged;
            _chkManualTablet.CheckedChanged += OnUiSettingChanged;
            _chkUseAccel.CheckedChanged += OnUiSettingChanged;
            _chkSwap90270.CheckedChanged += OnUiSettingChanged;
            _chkInvert180.CheckedChanged += OnUiSettingChanged;
            _chkExtMonitorProt.CheckedChanged += OnUiSettingChanged;
            _chkRestoreLandscape.CheckedChanged += OnUiSettingChanged;
            _chkStartup.CheckedChanged += OnStartupChanged;
            _numSensitivity.ValueChanged += OnUiSettingChanged;
            _numFlatZ.ValueChanged += OnUiSettingChanged;
            _numDelayMs.ValueChanged += OnUiSettingChanged;

            y += 284;

            // --- Group 3: Manual Test & Calibration Buttons ---
            GroupBox grpTest = new GroupBox();
            grpTest.Text = "Orientation Test & Emergency Controls";
            grpTest.Location = new Point(12, y);
            grpTest.Size = new Size(520, 82);
            this.Controls.Add(grpTest);

            Button btn0 = CreateButton("0 deg Landscape", 12, 24, 118, delegate { _controller.ManualRotate(NativeMethods.DMDO_DEFAULT, true); });
            Button btn90 = CreateButton("90 deg Portrait", 136, 24, 118, delegate { _controller.ManualRotate(NativeMethods.DMDO_90, true); });
            Button btn180 = CreateButton("180 deg Flipped", 260, 24, 118, delegate { _controller.ManualRotate(NativeMethods.DMDO_180, true); });
            Button btn270 = CreateButton("270 deg Portrait", 384, 24, 122, delegate { _controller.ManualRotate(NativeMethods.DMDO_270, true); });

            Button btnRestore = CreateButton("Restore Landscape (Ctrl+Alt+L)", 12, 52, 242, delegate { _controller.EmergencyRestoreLandscape(); });
            Button btnReinit = CreateButton("Re-initialize Sensors", 260, 52, 122, delegate { _controller.ReinitializeSensors(); });
            Button btnHide = CreateButton("Minimize to Tray", 384, 52, 122, delegate { this.Hide(); });

            grpTest.Controls.AddRange(new Control[] { btn0, btn90, btn180, btn270, btnRestore, btnReinit, btnHide });

            this.FormClosing += OnFormClosing;
        }

        private Label AddTelemetryRow(Control parent, string title, int y)
        {
            Label lblTitle = new Label
            {
                Text = title,
                Location = new Point(12, y),
                Size = new Size(110, 18),
                Font = new Font("Segoe UI", 9F, FontStyle.Bold)
            };
            Label lblValue = new Label
            {
                Text = "...",
                Location = new Point(124, y),
                Size = new Size(385, 18),
                AutoEllipsis = true
            };
            parent.Controls.Add(lblTitle);
            parent.Controls.Add(lblValue);
            return lblValue;
        }

        private Button CreateButton(string text, int x, int y, int width, EventHandler onClick)
        {
            Button btn = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(width, 24)
            };
            btn.Click += onClick;
            return btn;
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!AllowClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                this.Hide();
            }
        }

        public void SyncSettingsToUi(AppSettings s)
        {
            _loadingUi = true;
            try
            {
                _chkEnabled.Checked = s.Enabled;
                _chkRotationLock.Checked = s.RotationLocked;
                _cmbPostureMode.SelectedIndex = Math.Max(0, Math.Min(2, s.PostureModeInt));
                _chkManualTablet.Checked = s.ManualTabletModeActive;
                _chkManualTablet.Enabled = (s.Mode == PostureMode.ManualTabletMode);
                _chkUseAccel.Checked = s.UseAccelerometerEngine;
                _chkSwap90270.Checked = s.Swap90And270;
                _chkInvert180.Checked = s.Invert180;
                _chkExtMonitorProt.Checked = s.ExternalMonitorProtection;
                _chkRestoreLandscape.Checked = s.RestoreLandscapeOnLaptopOrExit;
                _chkStartup.Checked = SettingsManager.IsStartupEnabled();

                _numSensitivity.Value = (decimal)Math.Max(0.35, Math.Min(0.90, s.SensitivityThresholdG));
                _numFlatZ.Value = (decimal)Math.Max(0.65, Math.Min(0.98, s.FlatZDeadzoneG));
                _numDelayMs.Value = Math.Max(100, Math.Min(5000, s.DebounceDelayMs));
            }
            finally
            {
                _loadingUi = false;
            }
        }

        public void UpdateTelemetry(SensorSnapshot snap, DisplayStatusInfo disp, EngineState engine)
        {
            if (!this.Visible) return;

            _lblSensorStatus.Text = snap.StatusText;
            _lblAccel.Text = snap.AccelerometerAvailable
                ? string.Format("X={0:F2}g, Y={1:F2}g, Z={2:F2}g (|g|={3:F2}g)", snap.AccelX, snap.AccelY, snap.AccelZ, snap.AccelMagnitude)
                : "Not detected";
            _lblLidSdo.Text = snap.LidSdoAvailable ? snap.LidOrientation.ToString() : "Not detected";
            _lblBaseSdo.Text = snap.BaseSdoAvailable ? snap.BaseOrientation.ToString() : "Not detected";
            _lblPosture.Text = string.Format("{0} | SM_CONVERTIBLESLATEMODE={1}", engine.PostureLabel, engine.NativeSlateMetric);
            _lblDisplay.Text = string.Format("{0} ({1}x{2}) | {3} | Screens={4}",
                disp.InternalDeviceName, disp.Width, disp.Height,
                DisplayManager.FormatOrientationName(disp.CurrentOrientation),
                disp.ActiveDisplayCount);
            _lblLastAction.Text = engine.LastAction;
        }

        private void OnUiSettingChanged(object sender, EventArgs e)
        {
            if (_loadingUi) return;

            AppSettings updated = _controller.GetSettingsSnapshot();
            updated.Enabled = _chkEnabled.Checked;
            updated.RotationLocked = _chkRotationLock.Checked;
            updated.PostureModeInt = _cmbPostureMode.SelectedIndex;
            updated.ManualTabletModeActive = _chkManualTablet.Checked;
            updated.UseAccelerometerEngine = _chkUseAccel.Checked;
            updated.Swap90And270 = _chkSwap90270.Checked;
            updated.Invert180 = _chkInvert180.Checked;
            updated.ExternalMonitorProtection = _chkExtMonitorProt.Checked;
            updated.RestoreLandscapeOnLaptopOrExit = _chkRestoreLandscape.Checked;
            updated.SensitivityThresholdG = (double)_numSensitivity.Value;
            updated.FlatZDeadzoneG = (double)_numFlatZ.Value;
            updated.DebounceDelayMs = (int)_numDelayMs.Value;

            _chkManualTablet.Enabled = (updated.Mode == PostureMode.ManualTabletMode);
            _controller.ApplyNewSettings(updated);
        }

        private void OnStartupChanged(object sender, EventArgs e)
        {
            if (_loadingUi) return;
            _controller.ToggleStartup(_chkStartup.Checked);
        }
    }
}
