using System;
using System.Threading;
using System.Windows.Forms;

namespace Chords {
    internal static class Program {
        static string MutexName() {
#if CHORDS_TEST
            // Test builds run next to a real Chords: scope the single instance to the test's own
            // config folder, so a harness never collides with the Chords the user is running.
            string dir = Environment.GetEnvironmentVariable("CHORDS_CONFIG_DIR");
            if (!string.IsNullOrEmpty(dir)) {
                using (System.Security.Cryptography.MD5 md5 = System.Security.Cryptography.MD5.Create()) {
                    byte[] h = md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(dir.ToLowerInvariant()));
                    return "Local\\Chords.SingleInstance." + BitConverter.ToString(h).Replace("-", "");
                }
            }
#endif
            return "Local\\Chords.SingleInstance";
        }

        [STAThread]
        static void Main(string[] args) {
            // "--wait": started by the updater while the instance it replaced is still exiting.
            // Wait for the single-instance mutex instead of giving up at once.
            bool wait = args != null && Array.IndexOf(args, "--wait") >= 0;
            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName(), out createdNew)) {
                if (!createdNew && wait) {
                    DateTime until = DateTime.UtcNow.AddSeconds(10);
                    while (DateTime.UtcNow < until) {
                        Thread.Sleep(200);
                        try {
                            if (mutex.WaitOne(0)) { createdNew = true; break; }
                        } catch (AbandonedMutexException) { createdNew = true; break; }
                    }
                }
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
