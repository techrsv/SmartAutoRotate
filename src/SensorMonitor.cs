using System;
using System.Threading;
using Windows.Devices.Enumeration;
using Windows.Devices.Sensors;
using Windows.Foundation;

namespace SmartAutoRotate
{
    public class SensorSnapshot
    {
        public bool AccelerometerAvailable { get; set; }
        public double AccelX { get; set; }
        public double AccelY { get; set; }
        public double AccelZ { get; set; }
        public double AccelMagnitude { get; set; }

        public bool LidSdoAvailable { get; set; }
        public SimpleOrientation LidOrientation { get; set; }

        public bool BaseSdoAvailable { get; set; }
        public SimpleOrientation BaseOrientation { get; set; }

        public DateTime LastUpdateUtc { get; set; }
        public string StatusText { get; set; }
    }

    internal sealed class SensorMonitor : IDisposable
    {
        private readonly object _lock = new object();
        private Accelerometer _accelerometer;
        private SimpleOrientationSensor _lidSdo;
        private SimpleOrientationSensor _baseSdo;

        private SensorSnapshot _latest = new SensorSnapshot();
        private bool _disposed;
        private bool _suspended;

        public event EventHandler<SensorSnapshot> SensorUpdated;

        public SensorMonitor()
        {
            _latest.StatusText = "Initializing sensors...";
            _latest.LidOrientation = SimpleOrientation.NotRotated;
            _latest.BaseOrientation = SimpleOrientation.NotRotated;
        }

        public SensorSnapshot GetSnapshot()
        {
            lock (_lock)
            {
                SensorSnapshot copy = new SensorSnapshot();
                copy.AccelerometerAvailable = _latest.AccelerometerAvailable;
                copy.AccelX = _latest.AccelX;
                copy.AccelY = _latest.AccelY;
                copy.AccelZ = _latest.AccelZ;
                copy.AccelMagnitude = _latest.AccelMagnitude;
                copy.LidSdoAvailable = _latest.LidSdoAvailable;
                copy.LidOrientation = _latest.LidOrientation;
                copy.BaseSdoAvailable = _latest.BaseSdoAvailable;
                copy.BaseOrientation = _latest.BaseOrientation;
                copy.LastUpdateUtc = _latest.LastUpdateUtc;
                copy.StatusText = _latest.StatusText;
                return copy;
            }
        }

        public void Start()
        {
            ThreadPool.QueueUserWorkItem(delegate { InitializeSensors(); });
        }

        public void Suspend()
        {
            lock (_lock)
            {
                _suspended = true;
                DetachAllLocked();
                _latest.StatusText = "Suspended (sleep)";
            }
            RaiseUpdated();
        }

        public void ResumeAfterWake()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                // Allow Intel ISS / WUDFHost brief time to re-initialize after S3 resume
                Thread.Sleep(1500);
                lock (_lock)
                {
                    if (_disposed) return;
                    _suspended = false;
                }
                InitializeSensors();
            });
        }

        public void Reinitialize()
        {
            ThreadPool.QueueUserWorkItem(delegate { InitializeSensors(); });
        }

        private void InitializeSensors()
        {
            lock (_lock)
            {
                if (_disposed || _suspended) return;
                DetachAllLocked();
                _latest.StatusText = "Connecting to Windows sensors...";
            }

            Accelerometer acc = null;
            SimpleOrientationSensor lid = null;
            SimpleOrientationSensor baseSensor = null;
            string err = null;

            try
            {
                acc = Accelerometer.GetDefault();
                if (acc != null)
                {
                    uint interval = Math.Max(acc.MinimumReportInterval, 200u);
                    acc.ReportInterval = interval;
                }
            }
            catch (Exception ex)
            {
                err = "Accel init: " + ex.Message;
            }

            try
            {
                string selector = SimpleOrientationSensor.GetDeviceSelector();
                DeviceInformationCollection devs = AwaitWinRt(DeviceInformation.FindAllAsync(selector));
                foreach (DeviceInformation di in devs)
                {
                    SimpleOrientationSensor s = AwaitWinRt(SimpleOrientationSensor.FromIdAsync(di.Id));
                    if (s == null) continue;

                    // Panel #0000#5 is the lid/display panel; #0001#5 is the base panel
                    if (di.Id.IndexOf("#0001#", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (baseSensor == null) baseSensor = s;
                    }
                    else
                    {
                        if (lid == null) lid = s;
                    }
                }

                if (lid == null)
                {
                    lid = SimpleOrientationSensor.GetDefault();
                }
            }
            catch (Exception ex)
            {
                err = (err == null ? "" : err + "; ") + "SDO init: " + ex.Message;
            }

            lock (_lock)
            {
                if (_disposed || _suspended) return;

                _accelerometer = acc;
                _lidSdo = lid;
                _baseSdo = baseSensor;

                if (_accelerometer != null)
                {
                    _latest.AccelerometerAvailable = true;
                    try
                    {
                        AccelerometerReading r = _accelerometer.GetCurrentReading();
                        if (r != null) UpdateAccelLocked(r);
                    }
                    catch { }
                    _accelerometer.ReadingChanged += OnAccelerometerReadingChanged;
                }
                else
                {
                    _latest.AccelerometerAvailable = false;
                }

                if (_lidSdo != null)
                {
                    _latest.LidSdoAvailable = true;
                    try { _latest.LidOrientation = _lidSdo.GetCurrentOrientation(); }
                    catch { }
                    _lidSdo.OrientationChanged += OnLidOrientationChanged;
                }
                else
                {
                    _latest.LidSdoAvailable = false;
                }

                if (_baseSdo != null)
                {
                    _latest.BaseSdoAvailable = true;
                    try { _latest.BaseOrientation = _baseSdo.GetCurrentOrientation(); }
                    catch { }
                    _baseSdo.OrientationChanged += OnBaseOrientationChanged;
                }
                else
                {
                    _latest.BaseSdoAvailable = false;
                }

                _latest.LastUpdateUtc = DateTime.UtcNow;
                if (_latest.AccelerometerAvailable || _latest.LidSdoAvailable)
                {
                    _latest.StatusText = "Active (Event-driven)";
                }
                else
                {
                    _latest.StatusText = string.IsNullOrEmpty(err) ? "No orientation sensors detected" : err;
                }
            }

            RaiseUpdated();
        }

        private void OnAccelerometerReadingChanged(Accelerometer sender, AccelerometerReadingChangedEventArgs args)
        {
            if (args == null || args.Reading == null) return;
            lock (_lock)
            {
                if (_disposed || _suspended) return;
                UpdateAccelLocked(args.Reading);
            }
            RaiseUpdated();
        }

        private void OnLidOrientationChanged(SimpleOrientationSensor sender, SimpleOrientationSensorOrientationChangedEventArgs args)
        {
            if (args == null) return;
            lock (_lock)
            {
                if (_disposed || _suspended) return;
                _latest.LidOrientation = args.Orientation;
                _latest.LastUpdateUtc = DateTime.UtcNow;
            }
            RaiseUpdated();
        }

        private void OnBaseOrientationChanged(SimpleOrientationSensor sender, SimpleOrientationSensorOrientationChangedEventArgs args)
        {
            if (args == null) return;
            lock (_lock)
            {
                if (_disposed || _suspended) return;
                _latest.BaseOrientation = args.Orientation;
                _latest.LastUpdateUtc = DateTime.UtcNow;
            }
            RaiseUpdated();
        }

        private void UpdateAccelLocked(AccelerometerReading r)
        {
            _latest.AccelX = r.AccelerationX;
            _latest.AccelY = r.AccelerationY;
            _latest.AccelZ = r.AccelerationZ;
            _latest.AccelMagnitude = Math.Sqrt(r.AccelerationX * r.AccelerationX + r.AccelerationY * r.AccelerationY + r.AccelerationZ * r.AccelerationZ);
            _latest.LastUpdateUtc = DateTime.UtcNow;
        }

        private void DetachAllLocked()
        {
            if (_accelerometer != null)
            {
                try
                {
                    _accelerometer.ReadingChanged -= OnAccelerometerReadingChanged;
                    _accelerometer.ReportInterval = 0;
                }
                catch { }
                _accelerometer = null;
            }
            if (_lidSdo != null)
            {
                try { _lidSdo.OrientationChanged -= OnLidOrientationChanged; }
                catch { }
                _lidSdo = null;
            }
            if (_baseSdo != null)
            {
                try { _baseSdo.OrientationChanged -= OnBaseOrientationChanged; }
                catch { }
                _baseSdo = null;
            }
        }

        private void RaiseUpdated()
        {
            EventHandler<SensorSnapshot> handler = SensorUpdated;
            if (handler != null)
            {
                handler(this, GetSnapshot());
            }
        }

        private static T AwaitWinRt<T>(IAsyncOperation<T> op)
        {
            if (op.Status == AsyncStatus.Started)
            {
                using (ManualResetEventSlim mre = new ManualResetEventSlim(false))
                {
                    op.Completed = delegate { mre.Set(); };
                    mre.Wait();
                }
            }
            return op.GetResults();
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                DetachAllLocked();
            }
        }
    }
}
