using System;
using System.Threading;
using System.Windows.Forms;

namespace Chords {
    internal static class Program {
        [STAThread]
        static void Main() {
            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\Chords.SingleInstance", out createdNew)) {
                if (!createdNew) {
                    MessageBox.Show("Chords is already running.\r\nLook for its icon in the notification area (system tray).",
                        "Chords", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e) {
                    MessageBox.Show("Chords hit an unexpected error:\r\n\r\n" + e.Exception.Message,
                        "Chords", MessageBoxButtons.OK, MessageBoxIcon.Error);
                };
                Application.Run(new TrayApp());
            }
        }
    }
}
