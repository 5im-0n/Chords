using System;
using System.Reflection;
using Microsoft.Win32;

namespace Chords {
    /// <summary>"Run at startup" — a value under HKCU\...\CurrentVersion\Run.</summary>
    internal static class Autostart {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "Chords";

        public static string ExePath {
            get { return Assembly.GetExecutingAssembly().Location; }
        }

        public static bool IsEnabled() {
            try {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, false)) {
                    if (k == null) return false;
                    string v = k.GetValue(ValueName) as string;
                    if (string.IsNullOrEmpty(v)) return false;
                    v = v.Trim().Trim('"');
                    return string.Equals(v, ExePath, StringComparison.OrdinalIgnoreCase);
                }
            } catch {
                return false;
            }
        }

        public static void Set(bool enable) {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey)) {
                if (k == null) throw new InvalidOperationException("Cannot open the Run registry key.");
                if (enable) k.SetValue(ValueName, "\"" + ExePath + "\"", RegistryValueKind.String);
                else k.DeleteValue(ValueName, false);
            }
        }
    }
}
