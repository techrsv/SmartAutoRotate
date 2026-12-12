using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SmartAutoRotate
{
    public class DisplayStatusInfo
    {
        public string InternalDeviceName { get; set; }
        public string MonitorName { get; set; }
        public int ActiveDisplayCount { get; set; }
        public bool ExternalMonitorActive { get; set; }
        public int CurrentOrientation { get; set; }
        public uint Width { get; set; }
        public uint Height { get; set; }
        public uint RefreshRate { get; set; }
    }

    internal static class DisplayManager
    {
        public static DisplayStatusInfo GetStatus()
        {
            DisplayStatusInfo info = new DisplayStatusInfo();
            List<string> activeAdapters = new List<string>();
            string primaryAdapter = null;
            string internalAdapter = null;
            string internalMonitorDesc = string.Empty;

            for (uint i = 0; ; i++)
            {
                NativeMethods.DISPLAY_DEVICE dd = new NativeMethods.DISPLAY_DEVICE();
                dd.cb = Marshal.SizeOf(dd);
                if (!NativeMethods.EnumDisplayDevices(null, i, ref dd, 0))
                {
                    break;
                }

                if ((dd.StateFlags & NativeMethods.DISPLAY_DEVICE_ACTIVE) != 0)
                {
                    activeAdapters.Add(dd.DeviceName);
                    if ((dd.StateFlags & NativeMethods.DISPLAY_DEVICE_PRIMARY_DEVICE) != 0)
                    {
                        primaryAdapter = dd.DeviceName;
                    }

                    NativeMethods.DISPLAY_DEVICE mon = new NativeMethods.DISPLAY_DEVICE();
                    mon.cb = Marshal.SizeOf(mon);
                    if (NativeMethods.EnumDisplayDevices(dd.DeviceName, 0, ref mon, 0))
                    {
                        string id = mon.DeviceID ?? string.Empty;
                        string desc = mon.DeviceString ?? string.Empty;
                        if (id.IndexOf("AUO252B", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            desc.IndexOf("Integrated", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            desc.IndexOf("Internal", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            internalAdapter = dd.DeviceName;
                            internalMonitorDesc = desc;
                        }
                        else if (string.IsNullOrEmpty(internalMonitorDesc) && dd.DeviceName == primaryAdapter)
                        {
                            internalMonitorDesc = desc;
                        }
                    }
                }
            }

            if (string.IsNullOrEmpty(internalAdapter))
            {
                internalAdapter = !string.IsNullOrEmpty(primaryAdapter)
                    ? primaryAdapter
                    : (activeAdapters.Count > 0 ? activeAdapters[0] : @"\\.\DISPLAY1");
            }

            info.InternalDeviceName = internalAdapter;
            info.MonitorName = string.IsNullOrEmpty(internalMonitorDesc) ? "Internal Display" : internalMonitorDesc;
            info.ActiveDisplayCount = activeAdapters.Count;
            info.ExternalMonitorActive = (activeAdapters.Count > 1);

            NativeMethods.DEVMODE dm = new NativeMethods.DEVMODE();
            dm.dmSize = (ushort)Marshal.SizeOf(dm);
            if (NativeMethods.EnumDisplaySettingsEx(internalAdapter, NativeMethods.ENUM_CURRENT_SETTINGS, ref dm, NativeMethods.EDS_ROTATEDMODE))
            {
                info.CurrentOrientation = (int)dm.dmDisplayOrientation;
                info.Width = dm.dmPelsWidth;
                info.Height = dm.dmPelsHeight;
                info.RefreshRate = dm.dmDisplayFrequency;
            }

            return info;
        }

        public static bool SetOrientation(int targetOrientation, out string errorMessage)
        {
            errorMessage = null;
            if (targetOrientation < 0 || targetOrientation > 3)
            {
                errorMessage = "Invalid target orientation: " + targetOrientation;
                return false;
            }

            DisplayStatusInfo status = GetStatus();
            string deviceName = status.InternalDeviceName;

            NativeMethods.DEVMODE dm = new NativeMethods.DEVMODE();
            dm.dmSize = (ushort)Marshal.SizeOf(dm);
            if (!NativeMethods.EnumDisplaySettingsEx(deviceName, NativeMethods.ENUM_CURRENT_SETTINGS, ref dm, NativeMethods.EDS_ROTATEDMODE))
            {
                errorMessage = "EnumDisplaySettingsEx failed for " + deviceName;
                return false;
            }

            int currentOrientation = (int)dm.dmDisplayOrientation;
            if (currentOrientation == targetOrientation)
            {
                return true;
            }

            bool currentPortrait = (currentOrientation % 2) == 1;
            bool targetPortrait = (targetOrientation % 2) == 1;
            if (currentPortrait != targetPortrait)
            {
                uint tmp = dm.dmPelsWidth;
                dm.dmPelsWidth = dm.dmPelsHeight;
                dm.dmPelsHeight = tmp;
            }

            dm.dmDisplayOrientation = (uint)targetOrientation;
            dm.dmFields = NativeMethods.DM_DISPLAYORIENTATION | NativeMethods.DM_PELSWIDTH | NativeMethods.DM_PELSHEIGHT;

            int result = NativeMethods.ChangeDisplaySettingsEx(
                deviceName,
                ref dm,
                IntPtr.Zero,
                NativeMethods.CDS_UPDATEREGISTRY | NativeMethods.CDS_RESET,
                IntPtr.Zero);

            if (result != NativeMethods.DISP_CHANGE_SUCCESSFUL)
            {
                result = NativeMethods.ChangeDisplaySettingsEx(
                    deviceName,
                    ref dm,
                    IntPtr.Zero,
                    NativeMethods.CDS_UPDATEREGISTRY,
                    IntPtr.Zero);
            }

            if (result != NativeMethods.DISP_CHANGE_SUCCESSFUL)
            {
                errorMessage = string.Format("ChangeDisplaySettingsEx({0}, orient={1}) failed with code {2}", deviceName, targetOrientation, result);
                return false;
            }

            return true;
        }

        public static string FormatOrientationName(int orientation)
        {
            switch (orientation)
            {
                case NativeMethods.DMDO_DEFAULT: return "Landscape (0 deg)";
                case NativeMethods.DMDO_90:      return "Portrait (90 deg)";
                case NativeMethods.DMDO_180:     return "Landscape Flipped (180 deg)";
                case NativeMethods.DMDO_270:     return "Portrait Flipped (270 deg)";
                default:                         return "Unknown (" + orientation + ")";
            }
        }
    }
}
