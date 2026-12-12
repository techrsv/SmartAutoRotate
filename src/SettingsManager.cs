using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using Microsoft.Win32;

namespace SmartAutoRotate
{
    public enum PostureMode
    {
        AlwaysAutoRotate = 0,
        ExperimentalDualSensor = 1,
        ManualTabletMode = 2
    }

    [DataContract]
    public class AppSettings
    {
        [DataMember] public bool Enabled { get; set; }
        [DataMember] public bool RotationLocked { get; set; }
        [DataMember] public int PostureModeInt { get; set; }
        [DataMember] public bool ManualTabletModeActive { get; set; }
        [DataMember] public bool Swap90And270 { get; set; }
        [DataMember] public bool Invert180 { get; set; }
        [DataMember] public double SensitivityThresholdG { get; set; }
        [DataMember] public double FlatZDeadzoneG { get; set; }
        [DataMember] public int DebounceDelayMs { get; set; }
        [DataMember] public bool ExternalMonitorProtection { get; set; }
        [DataMember] public bool RestoreLandscapeOnLaptopOrExit { get; set; }
        [DataMember] public bool UseAccelerometerEngine { get; set; }

        public PostureMode Mode
        {
            get
            {
                if (Enum.IsDefined(typeof(PostureMode), PostureModeInt))
                {
                    return (PostureMode)PostureModeInt;
                }
                return PostureMode.AlwaysAutoRotate;
            }
            set { PostureModeInt = (int)value; }
        }

        public static AppSettings CreateDefault()
        {
            AppSettings s = new AppSettings();
            s.Enabled = true;
            s.RotationLocked = false;
            s.PostureModeInt = (int)PostureMode.AlwaysAutoRotate;
            s.ManualTabletModeActive = false;
            s.Swap90And270 = false;
            s.Invert180 = false;
            s.SensitivityThresholdG = 0.62;
            s.FlatZDeadzoneG = 0.86;
            s.DebounceDelayMs = 450;
            s.ExternalMonitorProtection = true;
            s.RestoreLandscapeOnLaptopOrExit = true;
            s.UseAccelerometerEngine = true;
            return s;
        }
    }

    internal static class SettingsManager
    {
        private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppRegName = "SmartAutoRotate";

        public static string AppFolderSettingsPath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json"); }
        }

        public static string UserSettingsPath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "SmartAutoRotate");
                return Path.Combine(dir, "settings.json");
            }
        }

        public static AppSettings Load()
        {
            AppSettings settings = TryLoadFrom(UserSettingsPath);
            if (settings == null)
            {
                settings = TryLoadFrom(AppFolderSettingsPath);
            }
            if (settings == null)
            {
                settings = AppSettings.CreateDefault();
            }
            Sanitize(settings);
            Save(settings);
            return settings;
        }

        private static AppSettings TryLoadFrom(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length == 0) return null;
                DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(AppSettings));
                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    return ser.ReadObject(ms) as AppSettings;
                }
            }
            catch
            {
                return null;
            }
        }

        private static void Sanitize(AppSettings s)
        {
            if (s.SensitivityThresholdG < 0.35 || s.SensitivityThresholdG > 0.90) s.SensitivityThresholdG = 0.62;
            if (s.FlatZDeadzoneG < 0.65 || s.FlatZDeadzoneG > 0.98) s.FlatZDeadzoneG = 0.86;
            if (s.DebounceDelayMs < 100 || s.DebounceDelayMs > 5000) s.DebounceDelayMs = 450;
        }

        public static void Save(AppSettings settings)
        {
            Sanitize(settings);
            byte[] jsonBytes;
            DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(AppSettings));
            using (MemoryStream ms = new MemoryStream())
            {
                ser.WriteObject(ms, settings);
                jsonBytes = ms.ToArray();
            }
            string rawJson = Encoding.UTF8.GetString(jsonBytes);
            string formatted = FormatJson(rawJson);

            SaveFileSafe(UserSettingsPath, formatted);
            SaveFileSafe(AppFolderSettingsPath, formatted);
        }

        private static void SaveFileSafe(string path, string content)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(path, content, Encoding.UTF8);
            }
            catch
            {
                // Ignore read-only folder fallback if app dir is not writable
            }
        }

        public static bool IsStartupEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppRegName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool SetStartupEnabled(bool enable, string exePath)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, true))
                {
                    if (key == null) return false;
                    if (enable)
                    {
                        key.SetValue(AppRegName, "\"" + exePath + "\" --minimized");
                    }
                    else
                    {
                        if (key.GetValue(AppRegName) != null)
                        {
                            key.DeleteValue(AppRegName, false);
                        }
                    }
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static string FormatJson(string json)
        {
            StringBuilder sb = new StringBuilder();
            int indent = 0;
            bool inQuotes = false;
            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (ch == '"' && (i == 0 || json[i - 1] != '\\'))
                {
                    inQuotes = !inQuotes;
                    sb.Append(ch);
                    continue;
                }
                if (inQuotes)
                {
                    sb.Append(ch);
                    continue;
                }
                if (ch == '{' || ch == '[')
                {
                    sb.Append(ch);
                    sb.AppendLine();
                    indent++;
                    sb.Append(new string(' ', indent * 2));
                }
                else if (ch == '}' || ch == ']')
                {
                    sb.AppendLine();
                    indent--;
                    sb.Append(new string(' ', Math.Max(0, indent) * 2));
                    sb.Append(ch);
                }
                else if (ch == ',')
                {
                    sb.Append(ch);
                    sb.AppendLine();
                    sb.Append(new string(' ', indent * 2));
                }
                else if (ch == ':')
                {
                    sb.Append(": ");
                }
                else
                {
                    sb.Append(ch);
                }
            }
            sb.AppendLine();
            return sb.ToString();
        }
    }
}
