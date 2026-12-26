using System;
using System.Drawing;
using System.Windows.Forms;

namespace Chords {
    /// <summary>
    /// The one application icon (the one embedded in Chords.exe), shared by the tray icon and
    /// by every window so they all show the same picture. The cached instance is never disposed.
    /// </summary>
    internal static class AppIcon {
        static Icon _icon;

        public static Icon Get() {
            if (_icon != null) return _icon;
            try {
                Icon i = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (i != null) _icon = i;
            } catch { }
            if (_icon == null) _icon = SystemIcons.Application;
            return _icon;
        }
    }
}
