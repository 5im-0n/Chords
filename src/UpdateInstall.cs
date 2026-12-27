using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace Chords {
    /// <summary>
    /// Downloads, verifies and swaps in a newer Chords.exe. A release ships one self-contained
    /// exe, so an update is just a file replacement: the running exe is renamed out of the way
    /// (Windows allows renaming a running image, it only refuses to write to it), the new file
    /// takes its name, and the new process starts with --wait while this one exits.
    /// </summary>
    internal static class UpdateInstaller {
        public const long MaxBytes = 20L * 1024 * 1024;   // sanity cap on the download

        /// <summary>Where the verified download is kept. Inside the config folder, so CHORDS_CONFIG_DIR isolates it.</summary>
        public static string UpdatesFolder {
            get { return Path.Combine(Config.FolderPath, "updates"); }
        }

        /// <summary>The staged copy of the new exe: same folder (and volume) as the running one, so the swap is a rename.</summary>
        public static string StagedPath {
            get { return Application.ExecutablePath + ".new"; }
        }

        /// <summary>
        /// Downloads the release's exe, checks its SHA-256 digest and its stamped version, and
        /// leaves a verified copy as Chords.exe.new next to the running exe. Returns false when
        /// "cancelled" asked to stop (nothing is staged and the partial file is gone); throws
        /// with a user-readable message on any failure. "verifying" runs once the download is in.
        /// </summary>
        public static bool Stage(ReleaseInfo rel, Action<long, long> progress, Func<bool> cancelled, Action verifying) {
            if (rel == null || string.IsNullOrEmpty(rel.ExeUrl))
                throw new InvalidOperationException("the release has no Chords executable to download.");
            if (!UpdateSource.IsAllowedUrl(rel.ExeUrl))
                throw new InvalidOperationException("the download address is not on github.com: " + rel.ExeUrl);
            if (string.IsNullOrEmpty(rel.Sha256))
                throw new InvalidOperationException("the release publishes no SHA-256 digest, so the download cannot be verified.");

            Directory.CreateDirectory(UpdatesFolder);
            string part = Path.Combine(UpdatesFolder, "Chords-" + rel.Tag + ".exe.part");
            string done = Path.Combine(UpdatesFolder, "Chords-" + rel.Tag + ".exe");
            try {
                if (!Download(rel.ExeUrl, part, progress, cancelled)) return false;
                if (verifying != null) verifying();
                if (cancelled != null && cancelled()) return false;

                string hash = Sha256File(part);
                if (!string.Equals(hash, rel.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("the downloaded file does not match the release's SHA-256 digest.");

                string product = null;
                try { product = FileVersionInfo.GetVersionInfo(part).ProductVersion; } catch { }
                if (!string.Equals(product, rel.Tag, StringComparison.Ordinal))
                    throw new InvalidOperationException("the downloaded file reports version \"" + (product ?? "") +
                                                        "\" instead of " + rel.Tag + ".");

                if (cancelled != null && cancelled()) return false;
                if (File.Exists(done)) File.Delete(done);
                File.Move(part, done);
            } finally {
                try { if (File.Exists(part)) File.Delete(part); } catch { }
            }

            if (cancelled != null && cancelled()) return false;

            try {
                File.Copy(done, StagedPath, true);
            } catch (Exception ex) {
                throw new InvalidOperationException("Chords could not write to its own folder (" + Application.StartupPath +
                                                    ").\r\n" + ex.Message);
            }
            return true;
        }

        static bool Download(string url, string path, Action<long, long> progress, Func<bool> cancelled) {
            HttpWebRequest req = Http.Create(url);
            using (WebResponse resp = req.GetResponse())
            using (Stream input = resp.GetResponseStream())
            using (FileStream output = new FileStream(path, FileMode.Create, FileAccess.Write)) {
                long total = resp.ContentLength;
                byte[] buffer = new byte[16384];
                long got = 0;
                int n;
                while (true) {
                    if (cancelled != null && cancelled()) return false;
                    n = input.Read(buffer, 0, buffer.Length);
                    if (n <= 0) break;
                    got += n;
                    if (got > MaxBytes) throw new InvalidOperationException("the download is larger than expected.");
                    output.Write(buffer, 0, n);
                    if (progress != null) progress(got, total);
                }
            }
            return true;
        }

        public static string Sha256File(string path) {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path)) {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>
        /// Replaces the running Chords.exe with the staged copy and starts the new exe. The old
        /// exe stays behind as Chords.exe.old (still in use by this process) and is deleted on a
        /// later start. The caller must exit right after, so the new process can take the
        /// single-instance mutex (it is started with --wait for that).
        /// </summary>
        public static void SwapAndRestart() {
            string exe = Application.ExecutablePath;
            string old = exe + ".old";
            string staged = exe + ".new";
            if (!File.Exists(staged))
                throw new InvalidOperationException("the downloaded update is missing (" + staged + ").");

            try { if (File.Exists(old)) File.Delete(old); } catch { }
            File.Move(exe, old);
            try {
                File.Move(staged, exe);
            } catch {
                try { File.Move(old, exe); } catch { }   // put the old exe back so Chords still starts
                throw;
            }

            ProcessStartInfo psi = new ProcessStartInfo(exe, "--wait");
            psi.UseShellExecute = false;
            psi.WorkingDirectory = Path.GetDirectoryName(exe);
            Process.Start(psi);
        }
    }
}
