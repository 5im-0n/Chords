// End-to-end check of the self-updater, without touching GitHub or the real installation.
//
// A tiny HTTP server on 127.0.0.1 pretends to be the GitHub releases API:
//   - "old" build: Chords-v0.0.1.exe, copied to a temp folder as the installed Chords.exe
//   - "new" build: Chords-v0.0.2.exe, served as the release asset with its real sha256
//
// 1. autoUpdate off: the app asks for the latest release but leaves itself alone.
// 2. autoUpdate on:  the app downloads the exe, verifies it, swaps it in and restarts as v0.0.2.
//    The restarted instance must be a new process that runs normally (it acquired the
//    single-instance mutex thanks to --wait) and deletes Chords.exe.old.
//
// Each Chords runs with CHORDS_CONFIG_DIR and CHORDS_UPDATE_FEED pointing at temp locations and
// CHORDS_UPDATE_TEST=1 (allows the loopback http URL). The real config and the real Chords are
// never touched; the processes started here are found by their exe path and killed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

static class UpdateE2E {
    static int _failures;

    static void Check(bool cond, string name) {
        Console.WriteLine((cond ? "ok   " : "FAIL ") + name);
        if (!cond) _failures++;
    }

    static void Eq(string expected, string actual, string name) {
        bool ok = string.Equals(expected, actual, StringComparison.Ordinal);
        Console.WriteLine((ok ? "ok   " : "FAIL ") + name + (ok ? "" : " (got \"" + actual + "\", expected \"" + expected + "\")"));
        if (!ok) _failures++;
    }

    // ------------------------------------------------------------------ helpers

    static string FileVersion(string path) {
        try { return FileVersionInfo.GetVersionInfo(path).ProductVersion; } catch { return null; }
    }

    static bool WaitUntil(Func<bool> cond, int timeoutMs) {
        int end = Environment.TickCount + timeoutMs;
        while (Environment.TickCount < end) {
            if (cond()) return true;
            Thread.Sleep(100);
        }
        return cond();
    }

    static List<Process> FindByPath(string exePath) {
        List<Process> list = new List<Process>();
        foreach (Process p in Process.GetProcessesByName("Chords")) {
            try {
                if (string.Equals(p.MainModule.FileName, exePath, StringComparison.OrdinalIgnoreCase)) list.Add(p);
            } catch { }
        }
        return list;
    }

    static void KillAll(string exePath) {
        foreach (Process p in FindByPath(exePath)) {
            try { if (!p.HasExited) p.Kill(); } catch { }
        }
    }

    static Process StartChords(string exe, string configDir, FeedServer feed) {
        ProcessStartInfo psi = new ProcessStartInfo(exe);
        psi.UseShellExecute = false;
        psi.WorkingDirectory = Path.GetDirectoryName(exe);
        psi.EnvironmentVariables["CHORDS_CONFIG_DIR"] = configDir;
        psi.EnvironmentVariables["CHORDS_UPDATE_FEED"] = feed.FeedUrl;
        psi.EnvironmentVariables["CHORDS_UPDATE_TEST"] = "1";
        return Process.Start(psi);
    }

    /// <summary>update.json as the app writes it. lastCheckUtc in the past = check right away.</summary>
    static void WriteSettings(string configDir, bool autoUpdate) {
        Directory.CreateDirectory(configDir);
        string json = "{\n  \"autoUpdate\": " + (autoUpdate ? "true" : "false") + ",\n" +
                      "  \"lastCheckUtc\": \"0001-01-01T00:00:00.0000000Z\",\n" +
                      "  \"skippedVersion\": \"\"\n}\n";
        File.WriteAllText(Path.Combine(configDir, "update.json"), json, new UTF8Encoding(false));
    }

    // ------------------------------------------------------------------ main

    [STAThread]
    static int Main(string[] args) {
        string oldExe = args.Length > 0 ? args[0] : "bin\\test\\upd-old\\Chords.exe";
        string newExe = args.Length > 1 ? args[1] : "bin\\test\\upd-new\\Chords.exe";

        string root = Path.Combine(Path.GetTempPath(), "chords-update-e2e-" + Guid.NewGuid().ToString("N"));
        FeedServer feed = null;
        try {
            Eq("v0.0.1", FileVersion(oldExe), "the 'old' build is stamped v0.0.1");
            Eq("v0.0.2", FileVersion(newExe), "the 'new' build is stamped v0.0.2");
            if (_failures > 0) return 1;

            feed = new FeedServer(File.ReadAllBytes(newExe));

            // ---- 1. auto-update off: check, but do not touch anything --------------------
            string dirA = Path.Combine(root, "noauto");
            string configA = Path.Combine(root, "noauto-config");
            Directory.CreateDirectory(dirA);
            string exeA = Path.Combine(dirA, "Chords.exe");
            File.Copy(oldExe, exeA);
            WriteSettings(configA, false);

            Process a = StartChords(exeA, configA, feed);
            bool askedA = WaitUntil(delegate { return feed.ReleasesRequested > 0; }, 20000);
            Check(askedA, "auto-update off: the app asked the feed for the latest release");
            Thread.Sleep(3000);   // give a (wrong) install time to happen
            Check(a != null && !a.HasExited, "auto-update off: Chords is still running");
            Eq("v0.0.1", FileVersion(exeA), "auto-update off: Chords.exe is still the old version");
            Check(!File.Exists(exeA + ".new") && !File.Exists(exeA + ".old"), "auto-update off: nothing was staged");
            Check(feed.ExeRequested == 0, "auto-update off: the release exe was not downloaded");
            if (a != null) { try { a.Kill(); a.WaitForExit(5000); } catch { } }

            // ---- 2. auto-update on: download, verify, swap, restart ------------------------
            feed.ReleasesRequested = 0;
            feed.ExeRequested = 0;
            string dirB = Path.Combine(root, "auto");
            string configB = Path.Combine(root, "auto-config");
            Directory.CreateDirectory(dirB);
            string exeB = Path.Combine(dirB, "Chords.exe");
            File.Copy(oldExe, exeB);
            WriteSettings(configB, true);

            Process b = StartChords(exeB, configB, feed);
            int oldPid = b != null ? b.Id : -1;

            bool swapped = WaitUntil(delegate { return FileVersion(exeB) == "v0.0.2"; }, 40000);
            Check(swapped, "auto-update on: Chords.exe was replaced by v0.0.2");
            Check(feed.ExeRequested == 1, "auto-update on: the release exe was downloaded exactly once");
            Check(File.Exists(Path.Combine(configB, "updates", "Chords-v0.0.2.exe")),
                "auto-update on: the verified download was kept in the updates folder");

            bool exited = b != null && b.WaitForExit(15000);
            Check(exited, "auto-update on: the old process exited after the swap");

            Process nb = null;
            int deadline = Environment.TickCount + 15000;
            while (Environment.TickCount < deadline && nb == null) {
                foreach (Process p in FindByPath(exeB)) {
                    if (p.Id != oldPid) { nb = p; break; }
                }
                if (nb == null) Thread.Sleep(150);
            }
            Check(nb != null, "auto-update on: the new version started");
            Check(nb != null && nb.Id != oldPid, "auto-update on: it runs in a new process");

            if (nb != null) {
                Thread.Sleep(1500);
                nb.Refresh();
                Check(!nb.HasExited, "auto-update on: the new instance is alive");
                Check(string.IsNullOrEmpty(nb.MainWindowTitle),
                    "auto-update on: the new instance runs normally (no 'already running' dialog)");
            }

            bool oldGone = WaitUntil(delegate { return !File.Exists(exeB + ".old"); }, 15000);
            Check(oldGone, "auto-update: Chords.exe.old was cleaned up by the new instance");

            KillAll(exeB);
            Thread.Sleep(500);
        } catch (Exception ex) {
            Console.WriteLine("ERROR " + ex);
            _failures++;
        } finally {
            if (feed != null) feed.Stop();
            KillAll(Path.Combine(root, "auto", "Chords.exe"));
            KillAll(Path.Combine(root, "noauto", "Chords.exe"));
            Thread.Sleep(300);
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }

        Console.WriteLine();
        Console.WriteLine(_failures == 0 ? "Update end-to-end checks passed." : _failures + " update check(s) FAILED.");
        return _failures == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ the fake release feed

    sealed class FeedServer {
        readonly TcpListener _listener;
        readonly byte[] _exe;
        readonly string _exeName = "Chords-v0.0.2.exe";
        readonly string _tag = "v0.0.2";
        readonly Thread _thread;
        volatile bool _running = true;
        public volatile int ReleasesRequested;
        public volatile int ExeRequested;

        public FeedServer(byte[] exe) {
            _exe = exe;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Start();
        }

        public string Port {
            get { return ((IPEndPoint)_listener.LocalEndpoint).Port.ToString(); }
        }

        public string FeedUrl { get { return "http://127.0.0.1:" + Port + "/releases/latest"; } }
        public string AssetUrl { get { return "http://127.0.0.1:" + Port + "/" + _exeName; } }

        public void Stop() {
            _running = false;
            try { _listener.Stop(); } catch { }
        }

        void Loop() {
            while (_running) {
                TcpClient client;
                try { client = _listener.AcceptTcpClient(); } catch { break; }
                try { Handle(client); } catch { } finally { try { client.Close(); } catch { } }
            }
        }

        void Handle(TcpClient client) {
            client.ReceiveTimeout = 5000;
            NetworkStream ns = client.GetStream();

            // read the request head up to the blank line
            StringBuilder head = new StringBuilder();
            byte[] one = new byte[1];
            while (ns.Read(one, 0, 1) == 1) {
                head.Append((char)one[0]);
                if (head.Length >= 4 && head.ToString(head.Length - 4, 4) == "\r\n\r\n") break;
                if (head.Length > 8192) break;
            }
            string first = head.ToString().Split('\r')[0];
            string[] parts = first.Split(' ');
            string path = parts.Length >= 2 ? parts[1] : "/";

            byte[] body;
            string type;
            int status = 200;
            string reason = "OK";
            if (path == "/releases/latest") {
                ReleasesRequested++;
                body = Encoding.UTF8.GetBytes(ReleaseJson());
                type = "application/json; charset=utf-8";
            } else if (path == "/" + _exeName) {
                ExeRequested++;
                body = _exe;
                type = "application/octet-stream";
            } else {
                body = Encoding.UTF8.GetBytes("not found");
                type = "text/plain";
                status = 404;
                reason = "Not Found";
            }

            string hdr = "HTTP/1.1 " + status + " " + reason + "\r\n" +
                         "Content-Type: " + type + "\r\n" +
                         "Content-Length: " + body.Length + "\r\n" +
                         "Connection: close\r\n\r\n";
            byte[] hb = Encoding.ASCII.GetBytes(hdr);
            ns.Write(hb, 0, hb.Length);
            ns.Write(body, 0, body.Length);
            ns.Flush();
        }

        string ReleaseJson() {
            string digest = "sha256:" + Sha256(_exe);
            return "{\n" +
                   "  \"tag_name\": \"" + _tag + "\",\n" +
                   "  \"draft\": false,\n" +
                   "  \"prerelease\": false,\n" +
                   "  \"html_url\": \"https://github.com/5im-0n/Chords/releases/tag/" + _tag + "\",\n" +
                   "  \"body\": \"update e2e\",\n" +
                   "  \"assets\": [\n" +
                   "    { \"name\": \"" + _exeName + "\", \"size\": " + _exe.Length + ", \"digest\": \"" + digest +
                   "\", \"browser_download_url\": \"" + AssetUrl + "\" }\n" +
                   "  ]\n" +
                   "}";
        }

        static string Sha256(byte[] data) {
            using (SHA256 sha = SHA256.Create()) {
                byte[] hash = sha.ComputeHash(data);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
