using System;
using Windows.Devices.Sensors;

namespace SmartAutoRotate
{
    public class EngineState
    {
        public string PostureLabel { get; set; }
        public bool RotationAllowed { get; set; }
        public int CandidateOrientation { get; set; }
        public bool HasCandidate { get; set; }
        public bool IsPausedExternalMonitor { get; set; }
        public string LastAction { get; set; }
        public int NativeSlateMetric { get; set; }
    }

    internal sealed class PostureEngine
    {
        private bool _experimentalInTablet = false;
        private int _pendingOrientation = -1;
        private DateTime _pendingSinceUtc = DateTime.MinValue;
        private string _lastAction = "Ready";

        public void ResetDebounce()
        {
            _pendingOrientation = -1;
            _pendingSinceUtc = DateTime.MinValue;
        }

        public void SetLastAction(string action)
        {
            _lastAction = action ?? "";
        }

        public EngineState Evaluate(
            AppSettings settings,
            SensorSnapshot snap,
            DisplayStatusInfo disp,
            out int? orientationToApply)
        {
            orientationToApply = null;

            EngineState state = new EngineState();
            state.NativeSlateMetric = NativeMethods.GetSystemMetrics(NativeMethods.SM_CONVERTIBLESLATEMODE);
            state.IsPausedExternalMonitor = settings.ExternalMonitorProtection && disp.ExternalMonitorActive;
            state.LastAction = _lastAction;

            if (!settings.Enabled)
            {
                state.PostureLabel = "Disabled";
                state.RotationAllowed = false;
                ResetDebounce();
                return state;
            }

            if (state.IsPausedExternalMonitor)
            {
                state.PostureLabel = "Paused (External Monitor)";
                state.RotationAllowed = false;
                ResetDebounce();
                return state;
            }

            if (settings.RotationLocked)
            {
                state.PostureLabel = "Rotation Locked";
                state.RotationAllowed = false;
                ResetDebounce();
                return state;
            }

            // Determine posture
            bool tabletActive = DetermineTabletPosture(settings, snap, state);
            state.RotationAllowed = tabletActive;

            int desiredOrientation;
            bool hasDesired = false;

            if (!tabletActive)
            {
                // In Laptop mode, automatically restore normal Landscape (0) if needed
                if (settings.RestoreLandscapeOnLaptopOrExit)
                {
                    desiredOrientation = NativeMethods.DMDO_DEFAULT;
                    hasDesired = true;
                }
                else
                {
                    desiredOrientation = disp.CurrentOrientation;
                    hasDesired = false;
                }
            }
            else
            {
                hasDesired = TryComputeDesiredOrientation(settings, snap, disp.CurrentOrientation, out desiredOrientation);
            }

            if (!hasDesired)
            {
                state.HasCandidate = false;
                state.CandidateOrientation = disp.CurrentOrientation;
                ResetDebounce();
                return state;
            }

            state.HasCandidate = true;
            state.CandidateOrientation = desiredOrientation;

            if (desiredOrientation == disp.CurrentOrientation)
            {
                ResetDebounce();
                return state;
            }

            // Debounce check
            DateTime now = DateTime.UtcNow;
            if (_pendingOrientation != desiredOrientation)
            {
                _pendingOrientation = desiredOrientation;
                _pendingSinceUtc = now;
                return state;
            }

            double elapsedMs = (now - _pendingSinceUtc).TotalMilliseconds;
            if (elapsedMs >= settings.DebounceDelayMs)
            {
                orientationToApply = desiredOrientation;
                ResetDebounce();
            }

            return state;
        }

        private bool DetermineTabletPosture(AppSettings settings, SensorSnapshot snap, EngineState state)
        {
            if (state.NativeSlateMetric == 0)
            {
                state.PostureLabel = "Tablet (Native Hardware)";
                return true;
            }

            switch (settings.Mode)
            {
                case PostureMode.ManualTabletMode:
                    state.PostureLabel = settings.ManualTabletModeActive
                        ? "Tablet (Manual Toggle)"
                        : "Laptop (Manual Toggle)";
                    return settings.ManualTabletModeActive;

                case PostureMode.ExperimentalDualSensor:
                    if (!snap.LidSdoAvailable && !snap.BaseSdoAvailable)
                    {
                        state.PostureLabel = "Dual-Sensor Unavailable (Fallback: Active)";
                        return true;
                    }

                    // Folded 360 flat: Base faces down while Lid faces up, OR lid rotated into portrait/inverted
                    if (snap.BaseSdoAvailable && snap.BaseOrientation == SimpleOrientation.Facedown)
                    {
                        _experimentalInTablet = true;
                    }
                    else if (snap.LidSdoAvailable &&
                             (snap.LidOrientation == SimpleOrientation.Rotated90DegreesCounterclockwise ||
                              snap.LidOrientation == SimpleOrientation.Rotated270DegreesCounterclockwise ||
                              snap.LidOrientation == SimpleOrientation.Rotated180DegreesCounterclockwise))
                    {
                        _experimentalInTablet = true;
                    }
                    else if (snap.BaseSdoAvailable && snap.BaseOrientation == SimpleOrientation.Faceup &&
                             snap.LidSdoAvailable && snap.LidOrientation == SimpleOrientation.NotRotated)
                    {
                        _experimentalInTablet = false;
                    }

                    state.PostureLabel = _experimentalInTablet
                        ? "Tablet (Dual-Sensor Inferred)"
                        : "Laptop (Dual-Sensor Inferred)";
                    return _experimentalInTablet;

                case PostureMode.AlwaysAutoRotate:
                default:
                    state.PostureLabel = "Active (Bypassing SM_CONVERTIBLESLATEMODE=1)";
                    return true;
            }
        }

        private bool TryComputeDesiredOrientation(AppSettings settings, SensorSnapshot snap, int currentOrientation, out int desiredOrientation)
        {
            desiredOrientation = currentOrientation;

            if (settings.UseAccelerometerEngine && snap.AccelerometerAvailable)
            {
                double x = snap.AccelX;
                double y = snap.AccelY;
                double z = snap.AccelZ;

                // If device is lying nearly flat on a table/lap, hold current orientation to prevent jitter
                if (Math.Abs(z) > settings.FlatZDeadzoneG)
                {
                    return false;
                }

                double thresh = settings.SensitivityThresholdG;
                double absX = Math.Abs(x);
                double absY = Math.Abs(y);

                // Pick dominant axis above threshold (with small hysteresis margin)
                if (absY >= thresh && absY > absX + 0.10)
                {
                    if (y < 0)
                    {
                        desiredOrientation = settings.Invert180 ? NativeMethods.DMDO_180 : NativeMethods.DMDO_DEFAULT;
                    }
                    else
                    {
                        desiredOrientation = settings.Invert180 ? NativeMethods.DMDO_DEFAULT : NativeMethods.DMDO_180;
                    }
                    return true;
                }

                if (absX >= thresh && absX > absY + 0.10)
                {
                    if (x < 0)
                    {
                        desiredOrientation = settings.Swap90And270 ? NativeMethods.DMDO_270 : NativeMethods.DMDO_90;
                    }
                    else
                    {
                        desiredOrientation = settings.Swap90And270 ? NativeMethods.DMDO_90 : NativeMethods.DMDO_270;
                    }
                    return true;
                }

                return false;
            }

            if (snap.LidSdoAvailable)
            {
                switch (snap.LidOrientation)
                {
                    case SimpleOrientation.NotRotated:
                        desiredOrientation = settings.Invert180 ? NativeMethods.DMDO_180 : NativeMethods.DMDO_DEFAULT;
                        return true;
                    case SimpleOrientation.Rotated180DegreesCounterclockwise:
                        desiredOrientation = settings.Invert180 ? NativeMethods.DMDO_DEFAULT : NativeMethods.DMDO_180;
                        return true;
                    case SimpleOrientation.Rotated90DegreesCounterclockwise:
                        desiredOrientation = settings.Swap90And270 ? NativeMethods.DMDO_270 : NativeMethods.DMDO_90;
                        return true;
                    case SimpleOrientation.Rotated270DegreesCounterclockwise:
                        desiredOrientation = settings.Swap90And270 ? NativeMethods.DMDO_90 : NativeMethods.DMDO_270;
                        return true;
                    case SimpleOrientation.Faceup:
                    case SimpleOrientation.Facedown:
                    default:
                        return false;
                }
            }

            return false;
        }
    }
}
