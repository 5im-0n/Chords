using System;
using System.Reflection;

namespace Chords {
    /// <summary>
    /// The version stamped into the exe at build time. build.bat has tools\MakeVersion.ps1 write
    /// obj\Version.g.cs with AssemblyInformationalVersion / AssemblyFileVersion, which csc turns
    /// into the Win32 version resource (Explorer &gt; Properties &gt; Details). Builds that skip
    /// that step (test.bat, e2e.bat) have no such attributes and report "dev".
    /// </summary>
    internal static class AppVersion {
        /// <summary>
        /// "v0.0.1" for a build made from a tag, "v0.0.1-3-g1a2b3c4-dirty" for a local build,
        /// "dev" for builds with no version stamped in.
        /// </summary>
        public static readonly string Display = Read();

        static string Read() {
            try {
                Assembly asm = typeof(AppVersion).Assembly;
                object[] attrs = asm.GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
                if (attrs.Length > 0) {
                    string s = ((AssemblyInformationalVersionAttribute)attrs[0]).InformationalVersion;
                    if (!string.IsNullOrEmpty(s)) return s;
                }
                // Fall back to the numeric assembly version when there is no informational one.
                Version v = asm.GetName().Version;
                if (v != null && v.Major + v.Minor + v.Build + v.Revision > 0) return "v" + v.ToString(3);
            } catch { }
            return "dev";
        }
    }
}
